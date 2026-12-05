using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **차량 코어** — 실제 <see cref="Vehicle"/>(ATV) 과 <see cref="VehicleYard"/> 를 가벼운 월드(균질 지형 + 평지/턱/크레이터, 플레이어·UI 없음)에서 본다.
    /// 모터 자체(경사·턱·굴·크레스트·설치물·차량끼리)는 <c>VehicleMotorTests</c> 가 맨 CC 로 증명했고, 여기서는 그 모터를 든 Vehicle 이:
    ///  - 레이어 행렬(차량↔플레이어·수레·차량 무시, 차량↔기본 충돌, Ensure 멱등)과 TagManager 이름 · 종류당 한 대 · 명세 크기 상자(콜라이더 없음)
    ///  - CharacterController 를 명세에서 매번 다시 읽는가 · Seat 뒤 위치/레이어 유지(껐다 켜기) · Tick 이음매가 결정적이고 입력 필드와 분리됐는가
    ///  - 평지 가속·최고속도·회전·후진·감속 곡선이 <see cref="VehicleSpec"/> 수치대로인가
    ///  - InRange(차체 가장자리 3m) · 조준 Raycast · 점유 칸(OccupiedCells = 모터 설치물 질의와 같은 식)
    ///  - CanInstall 의 거부 사유 각각(벽·바닥 없음·묻힘·다른 차량·플레이어·한 대뿐) · Install/Remove/Restore 왕복과 원자성(내용물 보존, 인벤 가득이면 아무것도 안 바뀜)
    ///  - Step: 입력으로 달린다 · 서 있으면 아무것도 안 한다 · 지형이 바뀌면 재안착한다 · 차량끼리 막는다(Others 배선)
    /// 를 지키는지 본다. 설치물 점유(MachineYard 연결)·진짜 부트스트랩 통합은 다음 슬라이스의 통합 테스트가 맡는다.
    /// 인벤 아이템(ATV 61 · 소형 트럭 62 · 대형 트럭 63)은 이제 있지만, 이 모터 리그에는 GameBootstrap 이 없어 <see cref="VehicleYard.ItemOf"/> 이음매가 비어 있다 —
    /// 그래서 여기서는 <see cref="StandInItem"/> 을 대역으로 이어 소비/회수가 그 이음매를 거쳐 같은 길로 도는지만 본다 (진짜 아이템 경로는 VehicleShopTests·VehicleInteractionTests 몫).
    /// </summary>
    public class VehicleTests : VehicleMotorTestBase
    {
        const float Dt = VehicleRig.Dt;
        const VehicleKind K = VehicleKind.Atv;

        /// <summary>ATV 인벤 아이템이 생기기 전의 대역. 설치가 한 개를 빼고 철거가 한 개 돌려주는 길만 본다.</summary>
        const ItemType StandInItem = ItemType.Vendor;

        VehicleYard yard;
        GameObject yardGo;
        GameObject playerGo;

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
            if (playerGo != null) UnityEngine.Object.Destroy(playerGo);
            if (yardGo != null) UnityEngine.Object.Destroy(yardGo);
            yield return null;
        }

        // ── 도우미 ──

        /// <summary>평지 바닥(y = F0) 위 조준점.</summary>
        static Vector3 Aim(float x, float z) => new Vector3(x, F0, z);

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) yard.Step(Dt);
        }

        Vehicle InstallAtv(float x = 20f, float z = LaneZ, float yaw = 90f)
        {
            Assert.IsTrue(yard.CanInstall(K, Aim(x, z), yaw, out string why), $"무대: ATV 를 놓을 수 있어야 한다 — {why}");
            Assert.IsTrue(yard.Install(K, Aim(x, z), yaw), "무대: ATV 설치");
            Steps(40);   // 지면에 앉힌다
            return Atv;
        }

        static VehicleInput Drive(float lookYaw, float x = 0f, float y = 1f) => new VehicleInput { Move = new Vector2(x, y), RouteBearingDeg = lookYaw };

        void MakePlayer(float x, float z)
        {
            playerGo = new GameObject("StandInPlayer") { layer = PhysicsLayers.Player };
            var cc = playerGo.AddComponent<CharacterController>();
            cc.radius = 0.35f; cc.height = 1.7f; cc.center = new Vector3(0f, 0.85f, 0f);
            playerGo.transform.position = new Vector3(x, F0 + 0.04f, z);
            Physics.SyncTransforms();
            yard.PlayerBody = cc;
        }

        static (int[] types, int[] counts) SlotsOf(Inventory inv)
        {
            var types = new int[inv.SlotCount];
            var counts = new int[inv.SlotCount];
            for (int i = 0; i < inv.SlotCount; i++) { types[i] = (int)inv.GetSlot(i).Type; counts[i] = inv.GetSlot(i).Count; }
            return (types, counts);
        }

        static string Dump(Inventory inv)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < inv.SlotCount; i++) sb.Append($"{(int)inv.GetSlot(i).Type}:{inv.GetSlot(i).Count} ");
            return sb.ToString();
        }

        // ═══ 레이어 ═══

        [UnityTest]
        public IEnumerator 레이어_행렬_차량은_플레이어_수레_차량끼리_무시하고_기본_레이어와는_충돌한다()
        {
            // 다른 테스트가 행렬을 어떻게 만졌든 Ensure 가 기대 상태를 세운다 (행렬은 전역·지속이다 — H15).
            Physics.IgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player, false);
            Physics.IgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Cart, false);
            Physics.IgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Vehicle, false);
            PhysicsLayers.Ensure();

            Assert.AreEqual("Vehicle", LayerMask.LayerToName(PhysicsLayers.Vehicle), "TagManager 에 레이어 10 이름");
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player), "차량↔플레이어 무시 (플레이어는 서 있는 차량을 통과한다)");
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Cart), "차량↔수레 무시");
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Vehicle), "차량↔차량 무시 (E10: CC↔CC 로는 트럭이 ATV 를 타고 넘는다 — 모터가 막는다)");
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Default), "차량↔기본(지형·지상·박스)은 충돌");

            // 멱등: 두 번 더 불러도 같은 상태
            PhysicsLayers.Ensure();
            PhysicsLayers.Ensure();
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player));
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Cart));
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Vehicle));
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Default));

            // 질의 마스크는 행렬에서 도출된다 — 기본 레이어만 보이고 플레이어·수레·차량은 안 보인다
            int mask = PhysicsLayers.MaskFor(PhysicsLayers.Vehicle);
            Assert.AreNotEqual(0, mask & (1 << PhysicsLayers.Default), "마스크에 기본 레이어");
            Assert.AreEqual(0, mask & (1 << PhysicsLayers.Player), "마스크에 플레이어 없음");
            Assert.AreEqual(0, mask & (1 << PhysicsLayers.Cart), "마스크에 수레 없음");
            Assert.AreEqual(0, mask & (1 << PhysicsLayers.Vehicle), "마스크에 차량 없음");
            Assert.AreEqual(mask, PhysicsLayers.VehicleMask());

            // 실제 차량 객체도 이 레이어다
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
                Assert.AreEqual(PhysicsLayers.Vehicle, yard.Get(kind).gameObject.layer, $"{kind} 레이어");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Ensure_는_바뀐_행렬을_다시_세운다()
        {
            Physics.IgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player, false);
            Assert.IsFalse(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player), "무대: 일부러 풀었다");
            // 설치(Seat)가 Ensure 를 다시 부른다 — 누가 행렬을 풀어 놨어도 차를 놓는 순간 고쳐진다
            InstallAtv();
            Assert.IsTrue(Physics.GetIgnoreLayerCollision(PhysicsLayers.Vehicle, PhysicsLayers.Player), "설치가 행렬을 다시 세웠다");
            yield return null;
        }

        // ═══ 만들기 · 종류당 한 대 ═══

        [UnityTest]
        public IEnumerator 종류당_한_대_Build_는_같은_객체를_돌려주고_꺼_둔다_칸_수와_색은_명세대로다()
        {
            var seen = new HashSet<Vehicle>();
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                var v = yard.Get(kind);
                Assert.IsNotNull(v, $"{kind} 가 만들어져 있다");
                Assert.AreSame(v, yard.Build(kind), $"{kind}: Build 를 또 불러도 같은 객체 (종류당 한 대)");
                Assert.IsFalse(v.gameObject.activeSelf, $"{kind}: 만들어 두고 꺼 둔다");
                Assert.IsFalse(yard.IsPlaced(kind));
                Assert.AreEqual(kind, v.Kind);
                Assert.AreEqual(VehicleSpec.SlotCount(kind), v.Inventory.SlotCount, $"{kind}: 인벤 칸 수");
                Assert.IsTrue(seen.Add(v), $"{kind}: 서로 다른 객체");
            }
            Assert.AreEqual(3, seen.Count);
            Assert.AreEqual(0, yard.PlacedCount);
            Assert.AreEqual(15, Atv.Inventory.SlotCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 차량_모델은_앞뒤로_길어지고_바퀴_네_개와_기존_충돌_캡슐을_쓴다()
        {
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                var v = yard.Get(kind);
                var body = v.transform.Find("Body");
                Assert.IsNotNull(body, $"{kind}: 몸통");
                var model = body.Find("Model");
                Assert.IsNotNull(model, $"{kind}: Meshy 모델을 표시해야 한다");
                // 차량은 시작 시 꺼져 있으므로 모델과 바퀴 파트까지 읽되 숨겨 둔 운전자는 제외한다.
                var driver = body.Find("Driver");
                Assert.IsNotNull(driver, $"{kind}: 운전자 모델");
                var renderers = System.Array.FindAll(body.GetComponentsInChildren<MeshRenderer>(true),
                    renderer => !renderer.transform.IsChildOf(driver));
                Assert.IsNotEmpty(renderers, $"{kind}: 모델 렌더러");
                Bounds modelBounds = renderers[0].bounds;
                foreach (var renderer in renderers) modelBounds.Encapsulate(renderer.bounds);
                Vector3 size = modelBounds.size;
                Assert.LessOrEqual(size.x, v.Controller.radius * 2f + 1e-4f, $"{kind}: 모델 폭");
                Assert.LessOrEqual(size.y, v.Controller.height + 1e-4f, $"{kind}: 모델 높이");
                float expectedLength = kind == VehicleKind.Atv ? 2.24f : kind == VehicleKind.SmallTruck ? 4.99f : 5.53f;
                Assert.AreEqual(expectedLength, size.z, 0.035f, $"{kind}: 모델 길이");
                if (kind == VehicleKind.Atv)
                    Assert.Less(Vector3.Distance(size, new Vector3(1.361f, 1.600f, 2.242f)), 0.008f, "기존 ATV 외형을 세 축 모두 80%로 줄인다");
                Assert.AreEqual(v.Foot.y, modelBounds.min.y, 1e-4f, $"{kind}: 타이어 바닥 높이");
                Assert.AreEqual(VehicleSpec.ControllerRadius(kind), v.Controller.radius, 1e-4f);
                Assert.AreEqual(VehicleSpec.ControllerHeight(kind), v.Controller.height, 1e-4f);
                foreach (var wheel in new[] { "FrontLeft", "FrontRight", "RearLeft", "RearRight" })
                    Assert.IsNotNull(body.Find($"Wheel{wheel}Pivot"), $"{kind}: {wheel} 바퀴 회전축");
                if (kind == VehicleKind.SmallTruck)
                {
                    var front = body.Find("WheelFrontLeftPivot");
                    var rear = body.Find("WheelRearLeftPivot");
                    float wheelbase = Vector3.Dot(front.position - rear.position, v.transform.forward);
                    Assert.AreEqual(2.90f, wheelbase, 0.035f, "소형 트럭의 차축 간격");
                    Assert.Greater(front.position.z, driver.position.z, "운전자는 앞차축 뒤에 앉는다");
                    Assert.Greater(driver.position.z, rear.position.z, "뒷차축은 운전석 뒤에 있다");
                    Bounds rearTire = rear.GetComponentInChildren<MeshRenderer>(true).bounds;
                    Assert.AreEqual(rearTire.size.y, rearTire.size.z, 0.07f, "길이를 늘려도 타이어 단면을 유지한다");
                    Assert.IsNotNull(model.Find("Glass"), "소형 트럭의 유리는 별도 렌더러다");
                    Debug.Log($"[검증] 소형 트럭 축간 {wheelbase:0.00}m, 뒷타이어 {rearTire.size.y:0.00}×{rearTire.size.z:0.00}m");
                }
                var colliders = v.GetComponentsInChildren<Collider>(true);
                Assert.AreEqual(1, colliders.Length, $"{kind}: 콜라이더 수 (CharacterController 만)");
                Assert.IsInstanceOf<CharacterController>(colliders[0]);
                Debug.Log($"[검증] {kind} Meshy 외곽 {size:0.00}m, 렌더러 {renderers.Length}개, 콜라이더 {colliders.Length}개");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 표시_쪽_롤과_피치는_상한_안에서_반동을_보이고_캡슐과_주행은_모터와_같다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            const int accelerationFrames = 46;
            const int steeringFrames = 38;
            const int brakingFrames = 190;
            int endTurn = accelerationFrames + steeringFrames;
            int frames = endTurn + brakingFrames;
            var vehicle = yard.Get(kind);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.SetParent(yardGo.transform, false);
            floor.transform.position = new Vector3(-40f, 19.5f, 32f);
            floor.transform.localScale = new Vector3(80f, 1f, 80f);
            vehicle.gameObject.SetActive(true);
            Vector3 start = new Vector3(-47f, 20f + VehicleSpec.SkinWidth(kind), 32f);
            var baseline = new (Vector3 foot, Quaternion rotation, float speed, bool grounded, bool blocked)[frames];
            var body = vehicle.transform.Find("Body");
            Vector2 limit = VehicleSpec.BodyLeanLimits(kind);
            float radius = vehicle.Controller.radius, height = vehicle.Controller.height;
            Vector3 center = vehicle.Controller.center;
            float up = 0f, down = 0f, outward = 0f, returnRoll = 0f, maximumError = 0f;

            VehicleInput InputAt(int frame) => new VehicleInput
            {
                Move = frame < accelerationFrames ? Vector2.up
                    : frame < endTurn ? Vector2.one : Vector2.zero,
            };

            vehicle.Seat(start, 90f);
            for (int i = 0; i < frames; i++)
            {
                vehicle.Motor.Tick(InputAt(i), Dt);
                baseline[i] = (vehicle.Foot, vehicle.transform.rotation, vehicle.Speed,
                    vehicle.Controller.isGrounded, vehicle.Blocked);
            }

            vehicle.Seat(start, 90f);
            for (int i = 0; i < frames; i++)
            {
                vehicle.Input = InputAt(i);
                yard.Step(Dt);
                var expected = baseline[i];
                Vector2 lean = vehicle.VisualLeanDegrees;
                Assert.That(lean.x, Is.InRange(-limit.x, limit.x));
                Assert.That(lean.y, Is.InRange(-limit.y, limit.y));
                Assert.AreEqual(-lean.x, Mathf.Asin(body.forward.y) * Mathf.Rad2Deg, 0.05f, "피치는 표시 몸통에 적용된다");
                if (lean.y > 0.5f) Assert.Greater(body.right.y, 0f, "오른쪽이 올라가 바깥으로 기운다");
                float error = Vector3.Distance(vehicle.Foot, expected.foot);
                maximumError = Mathf.Max(maximumError, error);
                Assert.LessOrEqual(error, 0.001f, "같은 모터의 발 위치");
                Assert.LessOrEqual(Quaternion.Angle(vehicle.transform.rotation, expected.rotation), 0.01f);
                Assert.AreEqual(Vector3.up, vehicle.transform.up);
                Assert.AreEqual(expected.speed, vehicle.Speed, 0.001f);
                Assert.AreEqual(expected.grounded, vehicle.Controller.isGrounded);
                Assert.AreEqual(expected.blocked, vehicle.Blocked);
                if (i < accelerationFrames) up = Mathf.Max(up, -lean.x);
                if (i >= endTurn) down = Mathf.Max(down, lean.x);
                outward = Mathf.Max(outward, lean.y);
                if (i >= endTurn) returnRoll = Mathf.Min(returnRoll, lean.y);
            }

            Assert.Greater(up, limit.x * VehicleSpec.BodyLeanTargetFraction + 0.02f, "가속 피치가 스프링 목표를 살짝 지난다");
            Assert.Greater(down, 0.5f, "제동에서 앞으로 숙인다");
            Assert.Greater(outward, 0.5f, "우선회에서 몸통 오른쪽이 올라가 바깥으로 기운다");
            Assert.Less(returnRoll, -0.01f, "롤 복귀가 중립을 살짝 지나 돌아온다");
            Assert.Less(vehicle.VisualLeanDegrees.magnitude, 0.03f);
            Assert.Less(Quaternion.Angle(body.localRotation, Quaternion.identity), 0.1f);
            Assert.AreEqual(radius, vehicle.Controller.radius);
            Assert.AreEqual(height, vehicle.Controller.height);
            Assert.AreEqual(center, vehicle.Controller.center);
            Debug.Log($"[Turn 2] {kind} pitch up {up:0.00}°, down {down:0.00}°, roll {outward:0.00}°, return {returnRoll:0.00}°, trajectory max {maximumError * 1000f:0.000} mm");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 몸통은_경사_법선을_부드럽게_따르고_직립_캡슐과_모터_궤적은_그대로다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            const float slope = 37.5f;
            yield return BuildSlope(slope);

            var v = yard.Get(kind);
            Assert.IsTrue(yard.Install(kind, Aim(SlopeX - 6f, LaneZ), 90f));
            var body = v.transform.Find("Body");
            Vector3 start = v.Foot;
            var input = Drive(90f);
            var trace = new List<(Vector3 foot, float speed, bool grounded, bool blocked)>();

            // 같은 차의 모터만 굴린 궤적을 기준으로 잡는다.
            v.Seat(start, 90f);
            // 등판 속도 검증은 VehicleShaftTests에서 한다. 여기서는 세 차종이 같은 지점까지 간 궤적을 비교한다.
            for (int i = 0; i < 540 && v.Foot.x < SlopeX + 21f; i++)
            {
                v.Motor.Tick(input, Dt);
                trace.Add((v.Foot, v.Speed, v.Controller.isGrounded, v.Blocked));
            }
            Assert.Greater(v.Foot.x, SlopeX + 20f,
                $"무대에서 경사를 올라야 한다. {kind}: 시작 {start}, 끝 {v.Foot}, 속도 {v.Speed:F2}m/s, 막힘 {v.Blocked}");

            v.Seat(start, 90f);
            v.Input = input;
            float mostTiltPerFrame = 0f;
            Vector3 previousUp = body.up;
            float radius = v.Controller.radius, height = v.Controller.height;
            Vector3 center = v.Controller.center;
            foreach (var expected in trace)
            {
                yard.Step(Dt);
                Assert.LessOrEqual(Vector3.Distance(expected.foot, v.Foot), 0.001f, "모터 궤적");
                Assert.AreEqual(expected.speed, v.Speed, 0.001f);
                Assert.AreEqual(expected.grounded, v.Controller.isGrounded);
                Assert.AreEqual(expected.blocked, v.Blocked);
                Assert.AreEqual(Vector3.up, v.transform.up, "충돌 캡슐은 직립");
                mostTiltPerFrame = Mathf.Max(mostTiltPerFrame, Vector3.Angle(previousUp, body.up));
                previousUp = body.up;
            }

            Vector3 surfaceUp = Quaternion.AngleAxis(slope, Vector3.forward) * Vector3.up;
            float pitch = Mathf.Asin(body.forward.y) * Mathf.Rad2Deg;
            float groundError = Vector3.Angle(body.up, surfaceUp);
            Debug.Log($"[검증] {v.DisplayName} 몸통 경사: {trace.Count}프레임 모터 궤적 동일, 기울기 오차 {groundError:0.00}°, 코 높임 {pitch:0.00}°, 한 프레임 최대 기울기 변화 {mostTiltPerFrame:0.00}°");
            Assert.Less(groundError, 4f, "차체가 37.5° 바닥 법선을 따라야 한다");
            Assert.Less(mostTiltPerFrame, 4.5f, "프레임 사이 몸통이 갑자기 기울었다");
            Assert.Greater(pitch, 32f, "오르막을 바라보면 앞쪽이 들려야 한다");
            Assert.AreEqual(radius, v.Controller.radius);
            Assert.AreEqual(height, v.Controller.height);
            Assert.AreEqual(center, v.Controller.center);

            // 경사에 재배치하면 처음 네 프레임 이후 모터가 쉬어도 겉모습은 계속 기운다.
            v.Seat(v.Foot, 90f);
            Assert.AreEqual(Quaternion.identity, body.localRotation);
            Steps(20);
            int ticksAtRest = v.TickCount;
            Steps(100);
            Assert.AreEqual(ticksAtRest, v.TickCount, "겉모습을 갱신하려고 모터를 깨우지 않는다");
            Assert.Less(Vector3.Angle(body.up, surfaceUp), 4f);
        }

        // ═══ CC 설정 · Seat ═══

        [UnityTest]
        public IEnumerator CC_설정은_명세에서_매번_다시_읽는다_한_번_복사하고_마는_게_아니다()
        {
            InstallAtv();
            var cc = Atv.Controller;
            void ExpectSpec(string when)
            {
                Assert.AreEqual(VehicleSpec.ControllerRadius(K), cc.radius, 1e-4f, $"{when}: 반지름");
                Assert.AreEqual(VehicleSpec.ControllerHeight(K), cc.height, 1e-4f, $"{when}: 높이");
                Assert.AreEqual(VehicleSpec.SkinWidth(K), cc.skinWidth, 1e-4f, $"{when}: skin");
                Assert.AreEqual(VehicleSpec.MaxSlopeDegrees + 3f, cc.slopeLimit, 1e-4f, $"{when}: slopeLimit");
                Assert.AreEqual(VehicleSpec.ControllerHeight(K) * 0.5f, cc.center.y, 1e-4f, $"{when}: 발바닥이 원점 (center.y)");
            }
            ExpectSpec("설치 직후");

            // 누가 CC 를 만졌다 (수레의 EnsureController 는 한 번만 복사해 이런 어긋남이 영영 남았다)
            cc.radius = 3f; cc.height = 9f; cc.skinWidth = 0.3f; cc.slopeLimit = 10f; cc.center = new Vector3(0f, 7f, 0f);
            Atv.Tick(Drive(90f, 0f, 0f), Dt);
            ExpectSpec("한 틱 뒤");

            cc.radius = 2f; cc.slopeLimit = 80f;
            Atv.Seat(Atv.Foot, 90f);
            ExpectSpec("Seat 뒤");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Seat_뒤에도_위치와_레이어가_유지된다_켜진_채_옮겨도_옛_자리로_되돌아가지_않는다()
        {
            var v = InstallAtv(20f, LaneZ, 90f);
            Assert.AreEqual(PhysicsLayers.Vehicle, v.gameObject.layer);
            Assert.AreEqual(F0 + VehicleSpec.SkinWidth(K), v.Foot.y, 0.03f, "지면 위 skin 에 앉았다");

            // 다른 곳으로 옮긴다 — 첫 Tick 전에도 새 자리, 몇 틱 뒤에도 새 자리 (CC 를 안 껐다 켜면 다음 Move 가 옛 위치로 되돌린다)
            var target = new Vector3(40f, F0 + 0.04f, 28f);
            v.Seat(target, 180f);
            Assert.AreEqual(target.x, v.Foot.x, 1e-3f, "Seat 직후 x");
            Assert.AreEqual(target.z, v.Foot.z, 1e-3f, "Seat 직후 z");
            Assert.AreEqual(180f, v.HeadingDeg, 1e-3f, "Seat 은 방향도 놓는다");
            Assert.IsTrue(v.Controller.enabled, "CC 는 켜진 채");
            Assert.AreEqual(PhysicsLayers.Vehicle, v.gameObject.layer, "Seat 뒤 레이어");
            for (int i = 0; i < 20; i++) v.Tick(Drive(0f, 0f, 0f), Dt);
            Assert.AreEqual(target.x, v.Foot.x, 0.01f, "20틱 뒤 x (옛 자리로 되돌아가지 않는다)");
            Assert.AreEqual(target.z, v.Foot.z, 0.01f, "20틱 뒤 z");
            Assert.AreEqual(PhysicsLayers.Vehicle, v.gameObject.layer);
            Assert.AreEqual(0f, v.Speed, 1e-4f, "Seat 은 속도를 비운다");
            yield return null;
        }

        // ═══ Tick 이음매 · 곡선 ═══

        [UnityTest]
        public IEnumerator Tick_이음매는_결정적이고_Input_필드를_읽지_않는다()
        {
            var v = InstallAtv(10f, LaneZ, 90f);
            var script = new List<VehicleInput>();
            for (int i = 0; i < 150; i++)
                script.Add(i < 60 ? Drive(90f) : i < 100 ? Drive(120f, 0f, 1f) : Drive(120f, 0f, 0f));

            (Vector3 pos, float speed, float heading) Run()
            {
                v.Seat(new Vector3(10f, F0 + 0.04f, LaneZ), 90f);
                for (int i = 0; i < 20; i++) v.Tick(Drive(90f, 0f, 0f), Dt);   // 앉히기
                foreach (var input in script) v.Tick(input, Dt);
                return (v.Foot, v.Speed, v.HeadingDeg);
            }

            var a = Run();
            var b = Run();
            Assert.AreEqual(a.pos.x, b.pos.x, 1e-4f, "같은 입력 → 같은 x");
            Assert.AreEqual(a.pos.y, b.pos.y, 1e-4f, "같은 입력 → 같은 y");
            Assert.AreEqual(a.pos.z, b.pos.z, 1e-4f, "같은 입력 → 같은 z");
            Assert.AreEqual(a.speed, b.speed, 1e-4f);
            Assert.AreEqual(a.heading, b.heading, 1e-4f);
            Assert.Greater(a.pos.x, 12f, "무대: 실제로 달렸다");

            // 이음매는 인자 입력만 본다 — 필드에 W 가 들어 있어도 Tick(0) 은 달리지 않는다
            v.Seat(new Vector3(10f, F0 + 0.04f, LaneZ), 90f);
            v.Input = Drive(90f);
            for (int i = 0; i < 40; i++) v.Tick(Drive(90f, 0f, 0f), Dt);
            Assert.AreEqual(0f, v.Speed, 1e-4f, "Input 필드의 W 를 읽지 않았다");
            Assert.AreEqual(10f, v.Foot.x, 0.01f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평지_가속_최고속도_후진_회전_감속_곡선이_명세_수치대로다()
        {
            var v = InstallAtv(4f, 36f, 90f);   // 실험 영역 x 2~62 · z 24~40 안에 머물도록 짧게 달리고 z 를 위쪽에서 시작한다 (영역 밖은 자연 지형 벽이다)
            float max = VehicleSpec.MaxSpeed(K), accel = VehicleSpec.Acceleration(K), turn = VehicleSpec.TurnRate(K);
            float friction = v.Motor.P.FrictionDecel;
            var sb = new StringBuilder();

            // 가속: W 유지 (시선 90 = 차 방향)
            float t90 = -1f;
            for (int f = 1; f <= 210; f++)
            {
                v.Tick(Drive(90f), Dt);
                if (t90 < 0f && v.Speed >= 0.9f * max) t90 = f * Dt;
            }
            float top = v.Speed;
            sb.AppendLine($"  가속(최대 {max:0.#}, 가속 {accel:0.#}): 90% 도달 {t90:0.000}s (이론 {0.9f * max / accel:0.000}s), 3.5초 뒤 {top:0.000} m/s");
            Assert.AreEqual(0.9f * max / accel, t90, 0.1f, "90% 속도까지의 시간 = 0.9·최대/가속");
            Assert.AreEqual(max, top, 0.02f, "최고 속도는 명세 최대 속도");
            Assert.LessOrEqual(top, max + 1e-3f, "최고 속도를 넘지 않는다");

            // 선회: 시선을 +20° 돌린다 → heading 이 따라붙되 프레임당 최대 선회 속도를 안 넘는다
            const float turnAngle = 20f;
            float heading0 = v.HeadingDeg, tAlign = -1f, worstStep = 0f, prev = heading0;
            for (int f = 1; f <= 60; f++)
            {
                v.Tick(Drive(heading0 + turnAngle), Dt);
                float step = Mathf.Abs(Mathf.DeltaAngle(prev, v.HeadingDeg));
                worstStep = Mathf.Max(worstStep, step);
                prev = v.HeadingDeg;
                if (tAlign < 0f && Mathf.Abs(Mathf.DeltaAngle(v.HeadingDeg, heading0 + turnAngle)) < 1f) tAlign = f * Dt;
            }
            sb.AppendLine($"  선회(최대 {turn:0}°/s): 시선 +{turnAngle:0}° 정렬까지 {tAlign:0.000}s (이론 {turnAngle / turn:0.000}s), 프레임당 최대 회전 {worstStep:0.000}° (상한 {turn * Dt:0.000}°)");
            Assert.Greater(tAlign, 0f, "heading 이 시선을 따라붙었다");
            Assert.AreEqual(turnAngle / turn, tAlign, 0.15f, "정렬 시간 ≈ 각도/선회 속도");
            Assert.LessOrEqual(worstStep, turn * Dt + 0.01f, "프레임당 회전은 최대 선회 속도 이하");
            Assert.Greater(v.Speed, 0.9f * max, "선회 중에도 속도가 유지된다");

            // 감속: 입력을 뗀다 (마찰)
            float tStop = -1f;
            for (int f = 1; f <= 300; f++)
            {
                v.Tick(Drive(heading0 + turnAngle, 0f, 0f), Dt);
                if (tStop < 0f && v.Speed < 0.05f) { tStop = f * Dt; break; }
            }
            sb.AppendLine($"  감속(마찰 {friction:0.#}): 정지까지 {tStop:0.000}s (이론 {top / friction:0.000}s)");
            Assert.AreEqual(top / friction, tStop, 0.2f, "정지까지 = 속도/마찰");

            // 후진: S 단독 — heading 유지, 최대 후진 속도 = 최대 속도 x 0.4
            v.Seat(new Vector3(40f, F0 + 0.04f, LaneZ), 90f);
            for (int f = 0; f < 20; f++) v.Tick(Drive(90f, 0f, 0f), Dt);
            for (int f = 0; f < 300; f++) v.Tick(Drive(200f, 0f, -1f), Dt);   // 시선을 일부러 딴 데 둔다
            float expectReverse = -VehicleSpec.MaxReverseSpeed(K);
            sb.AppendLine($"  후진: {v.Speed:0.000} m/s (기대 {expectReverse:0.000}), heading {v.HeadingDeg:0.0} (시선 200 이어도 90 유지)");
            Assert.AreEqual(expectReverse, v.Speed, 0.05f, "후진 최대 속도");
            Assert.AreEqual(90f, v.HeadingDeg, 0.5f, "후진 중 heading 유지");
            Assert.Less(v.Foot.x, 40f, "후진은 뒤로 간다");
            Debug.Log("[검증] 차량 평지 곡선 (Vehicle.Tick, ATV)\n" + sb);
            yield return null;
        }

        // ═══ 범위 · 조준 · 점유 칸 ═══

        [UnityTest]
        public IEnumerator InRange_는_차체_가장자리에서_수평_3m_경계다()
        {
            var v = InstallAtv(20f, LaneZ);
            float edge = v.Footprint;
            Assert.AreEqual(0.84f, edge, 1e-4f, "ATV 발자국 반지름 = E/2");
            Assert.AreEqual(3f, Vehicle.InteractRange);

            Vector3 f = v.Foot;
            Assert.IsTrue(v.InRange(new Vector3(f.x + edge + 3f - 0.02f, F0, f.z)), "경계 안쪽 2cm");
            Assert.IsFalse(v.InRange(new Vector3(f.x + edge + 3f + 0.02f, F0, f.z)), "경계 바깥 2cm");
            Assert.IsTrue(v.InRange(new Vector3(f.x, F0, f.z - edge - 3f + 0.02f)), "z 방향도 같다");
            Assert.IsFalse(v.InRange(new Vector3(f.x, F0, f.z - edge - 3f - 0.02f)));
            Assert.IsTrue(v.InRange(new Vector3(f.x + edge + 3f - 0.02f, F0 + 40f, f.z)), "높이는 안 본다 (수평 거리)");
            Assert.IsTrue(v.InRange(f), "차 위에 서 있어도 범위 안");
            Assert.AreEqual(-edge, v.EdgeDistance(f), 1e-4f);

            // 차량이 클수록 중심에서 더 멀어도 닿는다 (가장자리 기준)
            var truck = yard.Get(VehicleKind.SmallTruck);
            yard.Install(VehicleKind.SmallTruck, Aim(40f, LaneZ), 90f);
            Steps(40);
            float truckEdge = truck.Footprint;
            Assert.Greater(truckEdge, edge);
            Assert.IsTrue(truck.InRange(new Vector3(truck.Foot.x + truckEdge + 3f - 0.02f, F0, truck.Foot.z)), "트럭 경계 안");
            Assert.IsFalse(truck.InRange(new Vector3(truck.Foot.x + truckEdge + 3f + 0.02f, F0, truck.Foot.z)), "트럭 경계 밖");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 조준_Raycast_는_보이는_캡슐을_맞힌다_꺼진_차량은_안_맞는다()
        {
            var v = InstallAtv(20f, LaneZ);
            Vector3 f = v.Foot;
            var ray = new Ray(new Vector3(f.x + 5f, f.y + 0.8f, f.z), Vector3.left);
            Assert.IsTrue(v.Raycast(ray, 10f, out var hit), "옆에서 쏜 레이가 맞는다");
            float radius = VehicleSpec.ControllerRadius(K);
            float y = 0.8f - Vehicle.BodyCenterOffsetY(K);
            Assert.AreEqual(5f - Mathf.Sqrt(radius * radius - y * y), hit.distance, 0.003f, "보이는 캡슐 겉면까지 거리");
            Assert.Less(hit.distance, 5f, "레이가 차 가까이 닿는다");
            Assert.IsFalse(v.Raycast(new Ray(new Vector3(f.x + 5f, f.y + 0.8f, f.z + 4f), Vector3.left), 10f, out _), "빗나간 레이");
            Assert.IsFalse(v.Raycast(ray, 3f, out _), "닿지 않는 거리");

            var parked = yard.Get(VehicleKind.LargeTruck);
            Assert.IsFalse(parked.Raycast(new Ray(new Vector3(0f, 0f, 0f), Vector3.down), 100f, out _), "설치 안 된 차량은 안 맞는다");

            // 야드: 같은 줄에 선 두 차량 중 가까운 쪽을 돌려준다
            Assert.IsTrue(yard.Install(VehicleKind.SmallTruck, Aim(30f, LaneZ), 90f));
            Steps(40);
            var truck = yard.Get(VehicleKind.SmallTruck);
            var line = new Ray(new Vector3(45f, F0 + 0.8f, LaneZ), Vector3.left);
            Assert.AreSame(truck, yard.RaycastNearest(line, 40f, out var nearest), "가까운 트럭이 먼저");
            Assert.Less(nearest.distance, 15f, "트럭의 보이는 표면을 먼저 맞혔다");
            Assert.AreSame(v, yard.RaycastNearest(new Ray(new Vector3(12f, F0 + 0.8f, LaneZ), Vector3.right), 40f, out _), "반대쪽에서는 ATV 가 먼저");
            Assert.IsNull(yard.RaycastNearest(new Ray(new Vector3(45f, F0 + 0.8f, LaneZ + 8f), Vector3.left), 40f, out _), "빗나간 줄");
            yard.Remove(VehicleKind.SmallTruck);
            Assert.AreSame(v, yard.RaycastNearest(line, 40f, out _), "트럭을 걷으면 ATV 가 맞는다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 점유_칸은_발자국_원이_걸친_칸_열_x_차량_y_구간이고_ExtraOccupantName_이_같은_답이다()
        {
            var v = InstallAtv(20.5f, 32.5f);
            Vector3 foot = v.Foot;

            var cells = new List<Vector3Int>();
            int n = Vehicle.OccupiedCells(foot, K, cells);
            Vehicle.CellYRange(foot, K, out int y0, out int y1);
            Assert.AreEqual(F0, y0, "아래 칸: 발 위 0.25m 에서 시작");
            Assert.AreEqual(F0 + 1, y1, "윗 칸: 유효 높이 1.78 이 닿는 칸");
            Assert.AreEqual(9 * 2, n, "ATV(반지름 0.85)가 칸 중심 (20.5, 32.5) 에 서면 3x3 열 x 2층");
            foreach (var c in cells)
            {
                Assert.That(c.x, Is.InRange(19, 21)); Assert.That(c.z, Is.InRange(31, 33)); Assert.That(c.y, Is.InRange(y0, y1));
                Assert.IsTrue(v.Occupies(c), $"Occupies 가 OccupiedCells 와 같다: {c}");
                Assert.AreEqual("ATV", yard.ExtraOccupantName(c), $"{c}");
            }
            Assert.IsFalse(v.Occupies(new Vector3Int(22, y0, 32)), "바깥 열");
            Assert.IsFalse(v.Occupies(new Vector3Int(20, y1 + 1, 32)), "위 칸");
            Assert.IsFalse(v.Occupies(new Vector3Int(20, y0 - 1, 32)), "아래 칸 (바닥 속)");
            Assert.IsNull(yard.ExtraOccupantName(new Vector3Int(22, y0, 32)));

            // 모서리 열 — 칸 중심에서 가장 먼 열: 원이 모서리를 걸치는가 (0.5,0.5 → 0.707 < 0.85)
            Assert.IsTrue(v.Occupies(new Vector3Int(19, y0, 31)), "대각 열도 걸친다");

            // 설치 안 된 차량은 칸을 차지하지 않는다
            yard.Remove(K);
            Assert.IsNull(yard.ExtraOccupantName(new Vector3Int(20, y0, 32)));
            yield return null;
        }

        // ═══ CanInstall ═══

        [UnityTest]
        public IEnumerator CanInstall_평지는_통과하고_Install_뒤_지면_위_skin_에_앉는다()
        {
            Assert.IsTrue(yard.CanInstall(K, Aim(20f, LaneZ), Vector3.up, 90f, out string reason), reason);
            Assert.IsNull(reason);
            Assert.IsTrue(yard.Install(K, Aim(20f, LaneZ), 90f));
            Assert.IsTrue(yard.IsPlaced(K));
            Assert.AreEqual(1, yard.PlacedCount);
            Steps(40);
            Assert.AreEqual(20f, Atv.Foot.x, 0.01f);
            Assert.AreEqual(LaneZ, Atv.Foot.z, 0.01f);
            Assert.AreEqual(F0 + VehicleSpec.SkinWidth(K), Atv.Foot.y, 0.02f, "지면 + skin");
            Assert.AreEqual(90f, Atv.HeadingDeg, 0.01f);
            Assert.AreEqual(0f, Atv.Speed, 1e-3f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CanInstall_벽에_캡슐이_걸리면_자리가_없다()
        {
            yield return BuildLedge(5f, false);   // x=26 에서 5m 솟는 수직 벽
            bool near = yard.CanInstall(K, Aim(25.5f, LaneZ), 90f, out string reasonNear);
            bool far = yard.CanInstall(K, Aim(23.5f, LaneZ), 90f, out string reasonFar);
            Assert.IsFalse(near, "벽 0.5m 앞 — 반지름 0.81 캡슐이 걸린다");
            Assert.AreEqual(VehicleYard.NoRoomReason, reasonNear);
            Assert.IsTrue(far, $"벽 2.5m 앞은 놓을 수 있다: {reasonFar}");
            // 벽 속 (캡슐이 고체와 겹침)
            Assert.IsFalse(yard.CanInstall(K, new Vector3(28f, F0 + 2f, LaneZ), 90f, out string inside));
            Assert.AreEqual(VehicleYard.NoRoomReason, inside);
        }

        [UnityTest]
        public IEnumerator CanInstall_공중이면_바닥이_필요하고_바닥_위_0점5m_까지는_놓는다()
        {
            Assert.IsTrue(yard.CanInstall(K, new Vector3(20f, F0 + 0.5f, LaneZ), 90f, out string low), $"0.5m 위: {low}");
            Assert.IsFalse(yard.CanInstall(K, new Vector3(20f, F0 + 0.8f, LaneZ), 90f, out string high), "0.8m 위는 공중");
            Assert.AreEqual(VehicleYard.NoFloorReason, high);
            Assert.IsFalse(yard.CanInstall(K, new Vector3(20f, F0 + 6f, LaneZ), 90f, out string sky));
            Assert.AreEqual(VehicleYard.NoFloorReason, sky);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CanInstall_통째_고체_청크_속은_콜라이더가_없어도_밀도_보조_검사가_거른다()
        {
            // 통째로 고체인 청크는 메쉬(GameObject)가 없다 — Physics 질의는 그 속에 묻힌 캡슐을 못 본다 (껍질 메쉬). 밀도 장이 잡아야 한다.
            var inside = new Vector3(36f, -28f, 52f);
            float r = VehicleSpec.ControllerRadius(K), h = VehicleSpec.ControllerHeight(K);
            Vector3 foot = VehicleYard.FootFor(K, inside, Vector3.up);
            bool physicsSees = Physics.CheckCapsule(foot + Vector3.up * r, foot + Vector3.up * (h - r), r * 0.98f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore);
            Assert.IsFalse(physicsSees, "무대 가정: 이 자리엔 콜라이더가 없다 (통째 고체 청크)");
            Assert.IsTrue(world.Field.Sample(inside + Vector3.up) >= 0.5f, "무대 가정: 밀도 장은 고체다");

            Assert.IsFalse(yard.CanInstall(K, inside, 90f, out string reason), "묻힌 자리는 거부");
            Assert.AreEqual(VehicleYard.NoRoomReason, reason);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CanInstall_다른_차량과_겹치면_거부하고_사유에_그_이름이_있다_한_대뿐이다()
        {
            InstallAtv(20f, LaneZ);

            Assert.IsFalse(yard.CanInstall(K, Aim(40f, LaneZ), 90f, out string again), "같은 종류는 한 대뿐");
            Assert.AreEqual(VehicleYard.OnlyOneReason, again);

            // ATV(0.85) + 소형 트럭(1.275) = 2.125 — 1.5m 옆은 겹치고 3m 옆은 아니다
            Assert.IsFalse(yard.CanInstall(VehicleKind.SmallTruck, Aim(21.5f, LaneZ), 90f, out string overlap));
            StringAssert.Contains("ATV", overlap);
            StringAssert.Contains("있는 자리", overlap);
            Assert.IsTrue(yard.CanInstall(VehicleKind.SmallTruck, Aim(23f, LaneZ), 90f, out string apart), apart);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CanInstall_서_있는_플레이어와_겹치면_거부한다_멀면_통과한다()
        {
            MakePlayer(20f, LaneZ);
            Assert.IsFalse(yard.CanInstall(K, Aim(20.5f, LaneZ), 90f, out string reason), "플레이어 바로 옆");
            Assert.AreEqual(VehicleYard.PlayerReason, reason);
            Assert.IsFalse(yard.CanInstall(K, Aim(20f, LaneZ), 90f, out _), "플레이어 발밑");
            Assert.IsTrue(yard.CanInstall(K, Aim(22f, LaneZ), 90f, out string apart), $"2m 옆은 놓는다: {apart}");

            // 플레이어 CC 가 꺼져 있으면(탑승 중) 검사하지 않는다
            playerGo.GetComponent<CharacterController>().enabled = false;
            Assert.IsTrue(yard.CanInstall(K, Aim(20.5f, LaneZ), 90f, out string off), $"CC 가 꺼진 플레이어는 겹침으로 안 본다: {off}");
            yield return null;
        }

        // ═══ 설치 · 철거 · 복원 ═══

        [UnityTest]
        public IEnumerator Install_Remove_왕복_내용물이_보존되고_아이템이_인벤을_오간다()
        {
            var inv = Inventory.CreatePlayer();
            yard.PlayerInventory = inv;
            yard.ItemOf = _ => StandInItem;

            // 아이템이 없으면 설치가 안 되고 아무것도 안 바뀐다
            Assert.IsFalse(yard.Install(K, Aim(20f, LaneZ), 90f), "아이템 없이는 설치 불가");
            Assert.IsFalse(yard.IsPlaced(K));

            inv.Add(StandInItem, 1);
            int slot = -1;
            for (int i = 0; i < inv.SlotCount; i++) if (inv.GetSlot(i).Type == StandInItem) { slot = i; break; }
            Assert.GreaterOrEqual(slot, 0);
            // 다른 칸을 지정하면 거부 (고른 핫바 칸에서 빼야 한다)
            Assert.IsFalse(yard.Install(K, Aim(20f, LaneZ), 90f, slot == 0 ? 1 : 0), "엉뚱한 칸에서는 못 뺀다");
            Assert.IsTrue(yard.Install(K, Aim(20f, LaneZ), 90f, slot), "고른 칸에서 한 개를 빼 설치");
            Assert.AreEqual(0, inv.TotalCount(StandInItem), "아이템 소비");
            Steps(30);

            // 차량 인벤에 내용물
            Atv.Inventory.Add(ItemType.CopperOre, 250);
            Atv.Inventory.Add(ItemType.IronOre, 30);
            int copper = Atv.Inventory.TotalCount(ItemType.CopperOre), iron = Atv.Inventory.TotalCount(ItemType.IronOre);

            Assert.IsTrue(yard.CanRemove(K, out string why), why);
            Assert.IsTrue(yard.Remove(K));
            Assert.IsFalse(yard.IsPlaced(K), "철거하면 꺼진다");
            Assert.AreEqual(1, inv.TotalCount(StandInItem), "아이템이 돌아왔다");
            Assert.AreEqual(copper, inv.TotalCount(ItemType.CopperOre), "구리 내용물이 플레이어 인벤으로");
            Assert.AreEqual(iron, inv.TotalCount(ItemType.IronOre), "철 내용물이 플레이어 인벤으로");
            Assert.AreEqual(0, Atv.Inventory.TotalCount(), "차량 인벤은 비었다");

            // 다시 설치 (같은 실체를 다시 켠다)
            var same = Atv;
            Assert.IsTrue(yard.Install(K, Aim(24f, LaneZ), 0f));
            Assert.AreSame(same, Atv);
            Assert.AreEqual(0, inv.TotalCount(StandInItem));
            Assert.IsFalse(yard.CanInstall(K, Aim(30f, LaneZ), 0f, out _), "이미 설치돼 있다");
            Assert.IsFalse(yard.Install(K, Aim(30f, LaneZ), 0f), "두 번째 설치는 안 된다");
            Assert.AreEqual(0, inv.TotalCount(StandInItem), "거부된 설치는 아이템을 안 뺀다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Remove_는_원자적이다_인벤이_모자라면_아무것도_안_바뀐다_자리가_나면_된다()
        {
            InstallAtv();   // 인벤을 연결하기 전에 놓는다 (리그 모드: 아이템 소비 없음)
            var inv = Inventory.CreatePlayer();
            yard.PlayerInventory = inv;
            yard.ItemOf = _ => StandInItem;
            Atv.Inventory.Add(ItemType.CopperOre, 250);   // 100 + 100 + 50 = 3칸
            string vehicleBefore = Dump(Atv.Inventory);

            // 플레이어 인벤 18칸 중 15칸을 채워 빈 칸 3개 → 내용물 3칸 + 아이템 1칸 = 4칸이 필요하니 모자란다
            for (int i = 0; i < 15; i++) inv.SetSlot(i, ItemType.IronOre, 100);
            string playerBefore = Dump(inv);

            Assert.IsFalse(yard.CanRemove(K, out string reason));
            Assert.AreEqual(VehicleYard.InventoryFullReason, reason);
            Assert.IsFalse(yard.Remove(K), "자리가 모자라면 철거하지 않는다");
            Assert.IsTrue(yard.IsPlaced(K), "여전히 설치돼 있다");
            Assert.AreEqual(vehicleBefore, Dump(Atv.Inventory), "차량 내용물이 하나도 안 사라졌다");
            Assert.AreEqual(playerBefore, Dump(inv), "플레이어 인벤도 그대로");
            Assert.AreEqual(250, Atv.Inventory.TotalCount(ItemType.CopperOre));

            // 칸 하나를 비우면 (빈 칸 4개) 철거된다
            inv.SetSlot(14, ItemType.None, 0);
            Assert.IsTrue(yard.CanRemove(K, out reason), reason);
            Assert.IsTrue(yard.Remove(K));
            Assert.IsFalse(yard.IsPlaced(K));
            Assert.AreEqual(250, inv.TotalCount(ItemType.CopperOre), "내용물 전부 인벤으로");
            Assert.AreEqual(1, inv.TotalCount(StandInItem), "아이템도");
            Assert.AreEqual(0, Atv.Inventory.TotalCount());
            yield return null;
        }

        [UnityTest]
        public IEnumerator Remove_는_탑승_중이거나_달리는_중이면_거부하고_멈추면_된다()
        {
            var v = InstallAtv(8f, LaneZ, 90f);
            yard.PlayerInventory = Inventory.CreatePlayer();
            yard.ItemOf = _ => StandInItem;

            v.IsRidden = true;
            Assert.IsFalse(yard.CanRemove(K, out string why));
            Assert.AreEqual(VehicleYard.RiddenReason, why);
            Assert.IsFalse(yard.Remove(K));
            Assert.IsTrue(yard.IsPlaced(K));
            v.IsRidden = false;

            v.Input = Drive(90f);
            Steps(60);
            Assert.IsTrue(v.IsMoving, "무대: 달리는 중");
            Assert.IsFalse(yard.CanRemove(K, out why));
            Assert.AreEqual(VehicleYard.MovingReason, why);
            Assert.IsFalse(yard.Remove(K));
            Assert.IsTrue(yard.IsPlaced(K));

            v.Input = default;
            Steps(240);
            Assert.IsFalse(v.IsMoving);
            Assert.IsTrue(yard.CanRemove(K, out why), why);
            Assert.IsTrue(yard.Remove(K));

            Assert.IsFalse(yard.CanRemove(K, out why), "이미 걷었다");
            Assert.AreEqual(VehicleYard.NotPlacedReason, why);
            Assert.IsFalse(yard.Remove(K));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Restore_왕복_같은_자리에_같은_내용물로_돌아오고_놓을_수_없으면_아무것도_안_바뀐다()
        {
            var v = InstallAtv(22f, 30f, 135f);
            v.Inventory.Add(ItemType.GoldOre, 123);
            v.Inventory.Add(ItemType.CopperOre, 7);
            Vector3 foot = v.Foot;
            float yaw = v.HeadingDeg;
            var (types, counts) = SlotsOf(v.Inventory);
            string before = Dump(v.Inventory);

            yard.Clear();
            Assert.IsFalse(yard.IsPlaced(K), "Clear 로 꺼졌다");
            Assert.AreEqual(0, v.Inventory.TotalCount(), "Clear 가 내용물을 비웠다");

            Assert.IsTrue(yard.Restore(K, foot, yaw, types, counts), "같은 자리에 복원");
            Steps(30);
            Assert.IsTrue(yard.IsPlaced(K));
            Assert.AreEqual(foot.x, v.Foot.x, 0.01f); Assert.AreEqual(foot.y, v.Foot.y, 0.02f); Assert.AreEqual(foot.z, v.Foot.z, 0.01f);
            Assert.AreEqual(yaw, v.HeadingDeg, 0.01f, "방향 복원");
            Assert.AreEqual(before, Dump(v.Inventory), "내용물이 칸 순서까지 그대로");

            // 이미 설치돼 있으면 복원 불가
            Assert.IsFalse(yard.Restore(K, foot, yaw, types, counts), "이미 설치된 종류는 복원 안 됨");

            // 놓을 수 없는 자리 → false, 아무것도 안 바뀐다 (호출자가 환수한다)
            yard.Clear();
            yield return BuildLedge(5f, false);
            Assert.IsFalse(yard.Restore(K, new Vector3(25.7f, F0 + 0.04f, LaneZ), 90f, types, counts), "벽 속/벽 바로 앞");
            Assert.IsFalse(yard.IsPlaced(K), "실패하면 설치 안 됨");
            Assert.AreEqual(0, v.Inventory.TotalCount(), "실패하면 내용물도 복원 안 됨 (호출자가 types/counts 를 갖고 있다)");
            Assert.IsFalse(yard.Restore(K, new Vector3(23f, F0 + 3f, LaneZ), 90f, types, counts), "공중");
            Assert.IsFalse(yard.IsPlaced(K));
            Assert.IsTrue(yard.Restore(K, new Vector3(23f, F0 + 0.04f, LaneZ), 90f, types, counts), "멀쩡한 자리는 된다");
            Assert.AreEqual(before, Dump(v.Inventory));
        }

        // ═══ 조회 ═══

        [UnityTest]
        public IEnumerator NearestInRange_VehiclesNear_는_가장자리_기준_발_기준으로_다르게_센다()
        {
            var atv = InstallAtv(20f, LaneZ);
            Assert.IsTrue(yard.Install(VehicleKind.SmallTruck, Aim(26f, LaneZ), 90f));
            Steps(40);
            var truck = yard.Get(VehicleKind.SmallTruck);

            // (23, 32): ATV 가장자리 2.15 / 트럭 가장자리 1.725 → 트럭이 가깝다
            Assert.AreSame(truck, yard.NearestInRange(new Vector3(23f, F0, LaneZ)));
            // (17.5, 32): ATV 만 닿는다
            Assert.AreSame(atv, yard.NearestInRange(new Vector3(17.5f, F0, LaneZ)));
            Assert.IsNull(yard.NearestInRange(new Vector3(40f, F0, LaneZ)), "둘 다 멀다");

            // 발 기준 수평 거리 (상점 판매 합산 — 차체 크기와 무관)
            var near = new List<Vehicle>();
            yard.VehiclesNear(new Vector3(27.9f, F0 + 5f, LaneZ), 8f, near);   // 높이는 안 본다
            Assert.AreEqual(2, near.Count, "ATV 7.9 / 트럭 1.9 둘 다 8m 안");
            yard.VehiclesNear(new Vector3(28.1f, F0, LaneZ), 8f, near);
            Assert.AreEqual(1, near.Count, "ATV 8.1 은 밖");
            Assert.AreSame(truck, near[0]);
            Assert.AreEqual(0, yard.VehiclesNear(new Vector3(60f, F0, LaneZ), 8f, near));
            yield return null;
        }

        [UnityTest]
        public IEnumerator OverlapsBounds_와_CapsulesNear_는_입구_확장과_평탄화_훅이_쓰는_답을_준다()
        {
            var v = InstallAtv(20f, LaneZ);
            Vector3 f = v.Foot;

            // 상자 훅 (입구 확장 VehicleAt)
            Assert.AreEqual("ATV", yard.OverlapsBounds(new Bounds(new Vector3(20f, F0 + 1f, LaneZ), new Vector3(2f, 2f, 2f))), "차 위치를 감싼 상자");
            Assert.AreEqual("ATV", yard.OverlapsBounds(new Bounds(new Vector3(21.2f, F0 + 1f, LaneZ), new Vector3(1f, 2f, 1f))), "발자국 원(0.85)을 걸치는 상자");
            Assert.IsNull(yard.OverlapsBounds(new Bounds(new Vector3(22.2f, F0 + 1f, LaneZ), new Vector3(1f, 2f, 1f))), "원 바깥 (x 21.7 부터)");
            Assert.IsNull(yard.OverlapsBounds(new Bounds(new Vector3(20f, F0 + 5f, LaneZ), new Vector3(2f, 2f, 2f))), "위로 떨어진 상자");
            Assert.IsNull(yard.OverlapsBounds(new Bounds(new Vector3(20f, F0 - 5f, LaneZ), new Vector3(2f, 2f, 2f))), "아래로 떨어진 상자");

            // 충돌 캡슐 (평탄화 거부용) — 부풀린 모양: 반지름 r+skin, 발 skin 아래부터 유효 높이
            var caps = new List<PlayerCapsule>();
            Assert.AreEqual(1, yard.CapsulesNear(new Vector3(24f, F0, LaneZ), 5f, caps));
            Assert.IsTrue(caps[0].Present);
            Assert.AreEqual(f.y - VehicleSpec.SkinWidth(K), caps[0].Foot.y, 1e-4f);
            Assert.AreEqual(VehicleSpec.EffectiveWidth(K) * 0.5f, caps[0].Radius, 1e-4f);
            Assert.AreEqual(VehicleSpec.EffectiveHeight(K), caps[0].Height, 1e-4f);
            Assert.AreEqual(0, yard.CapsulesNear(new Vector3(50f, F0, LaneZ), 5f, caps), "먼 곳은 없다");
            yield return null;
        }

        // ═══ Step ═══

        [UnityTest]
        public IEnumerator Step_은_Input_으로_달리고_서_있으면_아무것도_안_한다()
        {
            var v = InstallAtv(8f, LaneZ, 90f);
            Assert.IsFalse(v.NeedsTick, "앉은 뒤 서 있는 차는 Tick 이 필요 없다");
            int ticks0 = v.TickCount;
            Steps(30);
            Assert.AreEqual(ticks0, v.TickCount, "서 있으면 Tick 을 안 돈다");

            v.Input = Drive(90f);
            Assert.IsTrue(v.NeedsTick);
            Steps(120);
            Assert.Greater(v.TickCount, ticks0 + 100, "입력이 있으면 매 프레임 Tick");
            Assert.Greater(v.Speed, 8f, "달리고 있다");
            Assert.Greater(v.Foot.x, 8f + 8f, "앞으로 갔다");
            Assert.IsTrue(v.IsMoving);

            // 입력을 뗀다 → 감속해서 선다 → 다시 Tick 을 안 돈다
            v.Input = default;
            Steps(240);
            Assert.AreEqual(0f, v.Speed, 1e-3f, "정지");
            Assert.IsFalse(v.NeedsTick);
            int stopped = v.TickCount;
            Steps(30);
            Assert.AreEqual(stopped, v.TickCount, "다시 서 있다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Step_은_지형이_바뀌면_서_있는_차를_깨워_재안착시킨다_구멍이_파이면_내려앉는다()
        {
            var v = InstallAtv(30f, LaneZ);
            Assert.AreEqual(0, v.WakeFramesLeft);
            Assert.IsFalse(v.NeedsTick);
            float y0 = v.Foot.y;
            int ticks0 = v.TickCount;

            // (a) 모양이 안 바뀌는 편집 (다른 곳의 Revision 만 오른다): 몇 프레임 깨어 Tick 하고 같은 자리에 선다
            SampleStage.InclusiveRange(new Vector3(50f, F0 - 3f, 38f), new Vector3(50.5f, F0 - 2.5f, 38.5f), out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            rig.Commit();
            Assert.AreNotEqual(v.SeenRevision, world.Revision, "무대: Revision 이 올랐다");
            Steps(1);
            Assert.AreEqual(world.Revision, v.SeenRevision, "Step 이 새 Revision 을 봤다");
            Assert.Greater(v.WakeFramesLeft, 0, "깨어났다");
            Steps(10);
            Assert.AreEqual(0, v.WakeFramesLeft);
            Assert.AreEqual(ticks0 + Vehicle.RestFrames, v.TickCount, "RestFrames 번 Tick 하고 다시 잔다");
            Assert.AreEqual(y0, v.Foot.y, 0.005f, "재안착해도 높이가 안 튄다");
            Assert.AreEqual(30f, v.Foot.x, 0.005f);

            // (b) 발밑에 구멍 — 차는 중력으로 내려앉는다
            rig.Carve(new Vector3(30f, F0, LaneZ), 2.5f);
            rig.Commit();
            Steps(90);
            Assert.Less(v.Foot.y, y0 - 1.0f, $"구멍 속으로 내려앉았다 (y {y0:0.00} → {v.Foot.y:0.00})");
            float landed = v.Foot.y;
            Steps(30);
            Assert.AreEqual(landed, v.Foot.y, 0.01f, "내려앉아 다시 섰다 (더 안 떨어진다)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Step_은_차량끼리_막는다_정지한_ATV_를_트럭이_타고_넘지도_밀지도_않는다()
        {
            // Others 배선은 야드가 한다 (모터 단독 증명은 VehicleMotorTests.P11). 설치된 차량이 둘 이상일 때만 이어진다.
            var atv = InstallAtv(34f, LaneZ);
            var truck = yard.Get(VehicleKind.SmallTruck);
            Assert.IsTrue(yard.Install(VehicleKind.SmallTruck, Aim(18f, LaneZ), 90f));
            Steps(40);
            Vector3 atvStart = atv.Foot;

            truck.Input = Drive(90f);
            Steps(400);

            float gapAtStop = (atv.Foot.x - truck.Foot.x) - (truck.Footprint + atv.Footprint);
            Debug.Log($"[검증] Step 차량끼리: 트럭 x={truck.Foot.x:0.000} ATV x={atv.Foot.x:0.000} 발자국 틈 {gapAtStop * 1000f:0.0}mm, 트럭 최고 y {truck.Foot.y - F0:+0.000}, ATV 움직임 {(atv.Foot - atvStart).magnitude * 1000f:0.0}mm");
            Assert.Less(truck.Foot.x, atv.Foot.x, "트럭이 ATV 를 지나치지 않았다");
            Assert.GreaterOrEqual(gapAtStop, -0.02f, "침투 2cm 이내");
            Assert.Less(gapAtStop, 0.1f, "맞닿을 때까지 갔다");
            Assert.Less(truck.Foot.y - F0, 0.3f, "올라타지 않았다");
            Assert.Less((atv.Foot - atvStart).magnitude, 0.01f, "정지한 차를 밀지 않았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Step_CPU_비용과_할당_달리는_ATV_한_대와_서_있는_트럭_한_대()
        {
            // 달리는 차량 Tick 한 번의 CPU 와 할당. Step 은 서 있는 차를 건너뛰고(NeedsTick), 달리는 차는 모터 한 틱이다. 프레임 예산 16.67ms 대비 무시할 만해야 하고 할당이 0 이어야 한다.
            InstallAtv(4f, LaneZ, 90f);
            yard.Install(VehicleKind.SmallTruck, Aim(10f, 38f), 90f);
            Steps(40);
            Atv.Input = Drive(90f);

            const int warm = 120, n = 600;
            var times = new double[n];
            double freq = System.Diagnostics.Stopwatch.Frequency / 1e6;
            long bytes0 = 0;
            for (int f = -warm; f < n; f++)
            {
                if (f % 150 == 0 && f >= 0) { Atv.Seat(new Vector3(4f, F0 + 0.04f, LaneZ), 90f); Atv.Input = Drive(90f); }   // 영역 끝에 닿기 전에 되돌린다
                if (f == 0) bytes0 = System.GC.GetAllocatedBytesForCurrentThread();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                yard.Step(Dt);
                double us = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) / freq;
                if (f >= 0) times[f] = us;
            }
            double allocPerStep = (System.GC.GetAllocatedBytesForCurrentThread() - bytes0) / (double)n;
            double sum = 0; foreach (var t in times) sum += t;
            System.Array.Sort(times);
            double avg = sum / n, p99 = times[(int)(n * 0.99)];
            Debug.Log($"[검증] 차량 Step CPU (ATV 달림 + 소형 트럭 정지, 경량 월드): 평균 {avg:0.0}µs / p99 {p99:0.0}µs / 최대 {times[n - 1]:0.0}µs, 틱당 할당 {allocPerStep:0.0}B (다른 Unity 가 동시에 돌면 p99·최대가 튄다 — 평균을 본다)");
            Assert.Less(avg, 500.0, "평균 Step 비용");
            Assert.LessOrEqual(allocPerStep, 8.0, "달리는 동안 틱당 할당 (GC 0)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Step_은_차량끼리_막는다_ATV_가_정지한_트럭에_전속으로_박아도_올라타거나_밀지_않는다()
        {
            // 반대 방향: 위 테스트는 트럭이 정지한 ATV 를 박는다(E10 의 위험한 쪽). 여기서는 ATV(빠르다, 11 m/s)가 정지한 소형 트럭을 박는다.
            var atv = InstallAtv(14f, LaneZ);
            var truck = yard.Get(VehicleKind.SmallTruck);
            Assert.IsTrue(yard.Install(VehicleKind.SmallTruck, Aim(40f, LaneZ), 90f));
            Steps(40);
            Vector3 truckStart = truck.Foot;

            atv.Input = Drive(90f);
            Steps(400);

            float gap = (truck.Foot.x - atv.Foot.x) - (atv.Footprint + truck.Footprint);
            Debug.Log($"[검증] Step 차량끼리(반대): ATV x={atv.Foot.x:0.000} 트럭 x={truck.Foot.x:0.000} 발자국 틈 {gap * 1000f:0.0}mm, ATV 최고 y {atv.Foot.y - F0:+0.000}, 트럭 움직임 {(truck.Foot - truckStart).magnitude * 1000f:0.0}mm");
            Assert.Less(atv.Foot.x, truck.Foot.x, "ATV 가 트럭을 지나치지 않았다");
            Assert.GreaterOrEqual(gap, -0.02f, "침투 2cm 이내");
            Assert.Less(gap, 0.1f, "맞닿을 때까지 갔다");
            Assert.Less(atv.Foot.y - F0, 0.3f, "올라타지 않았다");
            Assert.Less((truck.Foot - truckStart).magnitude, 0.01f, "정지한 트럭을 밀지 않았다");
            yield return null;
        }

        // ═══ 굴 폭 (실제 Vehicle) ═══

        /// <summary>굴 입구(방)에서 ATV 를 놓거나 다시 놓고 x = 44 에 닿을 때까지(최대 900프레임) 몬다. 닿았으면 true.</summary>
        bool DriveTunnel(out float endX, out int blockedFrames)
        {
            var spot = new Vector3(4.5f, F0, LaneZ);
            if (Atv.IsPlaced) Atv.Seat(new Vector3(spot.x, F0 + 0.1f, spot.z), 90f);
            else Assert.IsTrue(yard.Install(K, spot, 90f), "무대: 굴 앞 방에 ATV 를 놓는다");
            Steps(20);
            blockedFrames = 0;
            for (int f = 0; f < 900; f++)
            {
                Atv.Input = Drive(90f);
                yard.Step(Dt);
                if (Atv.Blocked) blockedFrames++;
                if (Atv.Foot.x >= 44f) break;
            }
            endX = Atv.Foot.x;
            return endX >= 44f;
        }

        [UnityTest]
        public IEnumerator 굴_폭_실측_단면이_유효폭보다_좁으면_ATV가_못_지나고_넉넉하면_지난다_곡괭이_굴은_불통_드릴_굴은_통과()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            float e = VehicleSpec.EffectiveWidth(K), eh = VehicleSpec.EffectiveHeight(K);

            foreach (float delta in new[] { -0.2f, -0.05f, 0.1f, 0.3f })
            {
                yield return BuildStraightTunnel(e + delta);   // 레이로 잰 실제 단면이 목표에 맞도록 드릴 구 반지름을 보정하며 판다
                bool pass = DriveTunnel(out float endX, out int blocked);
                sb.AppendLine($"  ATV E{delta:+0.00;-0.00} (실측 폭 {TunW:0.00} / 높이 {TunH:0.00}, 유효 폭 {e:0.00} / 유효 높이 {eh:0.00}): {(pass ? "통과" : "정지")} x={endX:0.0} 막힘 프레임 {blocked}");
                // 주의: 둥근 굴이라 폭과 높이가 거의 같고 캡슐 높이(1.70)가 굴 지름보다 먼저 막는다 — 이 시험은 사실상 높이 임계를 본다. -0.05(1.65m)가 "반드시 불통" 인 것도 이 모양에 기댄 것이다
                // (2r = 1.62 와 E = 1.70 사이는 폭만으로는 불확실 띠다). CC 반지름이 정하는 폭 임계는 아래 '굴_폭_임계는_높이와_따로_잰다' 가 높이 3m 틈으로 따로 본다.
                if (delta <= -0.05f && pass) failures.Add($"E{delta:0.00}: 실측 {TunW:0.00}/{TunH:0.00} 인데 통과했다");
                if (delta <= -0.05f && !pass && blocked == 0) failures.Add($"E{delta:0.00}: 못 지났는데 막힘 플래그(스톨 가드)가 안 섰다 (x={endX:0.0})");
                if (delta >= 0.1f && !pass) failures.Add($"E+{delta:0.00}: 실측 {TunW:0.00}/{TunH:0.00} 인데 못 지났다 (x={endX:0.0})");
            }

            foreach (var (name, radius, shouldPass) in new[] { ("곡괭이", 0.8f, false), ("드릴", 1.6f, true) })
            {
                rig.SetSdfXYZ(TunMin, TunMax, TunnelHostSd);
                float yc = F0 + radius * 0.97f;
                rig.CarveLine(new Vector3(6f, yc, LaneZ), new Vector3(58f, yc, LaneZ), radius, 0.8f);
                yield return Settle();
                MeasureTunnel(yc, out float w, out float h);
                bool pass = DriveTunnel(out float endX, out int blocked);
                sb.AppendLine($"  {name} 한 줄 굴 (실측 {w:0.00} / {h:0.00}): {(pass ? "통과" : "정지")} x={endX:0.0} 막힘 프레임 {blocked}");
                if (shouldPass && !pass) failures.Add($"{name} 굴을 ATV 가 못 지났다 (x={endX:0.0})");
                if (!shouldPass && pass) failures.Add($"{name} 굴을 ATV 가 지났다");
            }
            LogBlocks("굴 폭 (실제 Vehicle + VehicleYard.Step, ATV)", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        /// <summary>
        /// 높이가 넉넉한(3m) 곧은 **세로 틈**을 판다 — 폭만 바꾼다. 위의 둥근 굴은 폭과 높이가 거의 같아서 캡슐 높이(ATV 1.70)가 굴 지름보다 먼저 막으므로 폭 임계(CC 반지름)를 따로 못 잰다.
        /// 단면은 부호 있는 거리 함수의 평면이라 폭이 정확하다(레이로 잰 실측과 2cm 안).
        /// </summary>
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

        [UnityTest]
        public IEnumerator 굴_폭_임계는_높이와_따로_잰다_높이_3m_틈에서_2r보다_좁으면_못_지나고_넓으면_지난다()
        {
            // CC 반지름 r 이 정하는 폭 임계(= 2r = PassThroughWidth)가 지켜지는지를 높이와 분리해서 본다 (변이 A2: CC 반지름만 줄여도 둥근 굴 시험은 통과했다 — 높이가 먼저 막았기 때문).
            // 경계 ±0.05 안은 불확실 띠(VehicleSpec 주석: 정확히 2r 는 아직 막히고 +0.02 부터 지난다)라 띠 밖만 단언하고, 띠 안은 [검증] 로 남긴다.
            float e = VehicleSpec.EffectiveWidth(K), twoR = VehicleSpec.PassThroughWidth(K);
            var failures = new List<string>();
            var sb = new StringBuilder();
            foreach (var (label, width, expectPass) in new[]
            {
                ("E-0.20", e - 0.20f, false),
                ("2r-0.03", twoR - 0.03f, false),
                ("2r+0.05", twoR + 0.05f, true),
                ("E+0.10", e + 0.10f, true),
                ("E+0.30", e + 0.30f, true),
            })
            {
                yield return BuildSlot(width);
                Assert.AreEqual(width, TunW, 0.03f, $"무대: {label} 틈의 실측 폭");
                Assert.Greater(TunH, 2.9f, $"무대: {label} 틈의 높이는 넉넉해야 한다 (높이가 막으면 폭 임계를 못 잰다)");
                bool pass = DriveTunnel(out float endX, out int blocked);
                sb.AppendLine($"  ATV 틈 폭 {label} = {width:0.000} (실측 {TunW:0.000} / 높이 {TunH:0.00}; E {e:0.00}, 2r {twoR:0.00}): {(pass ? "통과" : "정지")} x={endX:0.0} 막힘 프레임 {blocked} (기대 {(expectPass ? "통과" : "정지")})");
                if (pass != expectPass) failures.Add($"{label}({width:0.00}m): {(pass ? "지났다" : "못 지났다")} — 기대는 {(expectPass ? "통과" : "정지")}");
                if (!expectPass && !pass && blocked == 0) failures.Add($"{label}: 못 지났는데 막힘 플래그(스톨 가드)가 안 섰다");
            }
            LogBlocks("굴 폭 임계 — 높이 3m 틈 (실제 Vehicle + VehicleYard.Step, ATV)", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator Step_은_설치된_차량이_없으면_아무것도_안_한다()
        {
            Assert.AreEqual(0, yard.PlacedCount);
            yard.Step(Dt);   // 예외 없이 지나간다
            yard.Step(0f);
            yard.Step(-1f);
            Assert.AreEqual(0, Atv.TickCount);
            yield return null;
        }
    }
}
