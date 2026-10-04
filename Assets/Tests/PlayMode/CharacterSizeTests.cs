using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 캡슐 크기 실측 + "실제 CharacterController.Move" 기반 통로 통과 재현.
    ///
    /// 이전 재현 테스트들은 Physics.CheckCapsule / OverlapBox / CapsuleCast 같은 정적 질의를 썼다.
    /// 정적 질의는 CharacterController 의 실제 이동 로직(skinWidth, stepOffset, 슬라이딩, depenetration)을
    /// 전혀 거치지 않는다. 여기서는 반드시 characterController.Move() 를 매 프레임 호출한다.
    ///
    /// 또 이전 이동 테스트는 Vector3.right 축 정렬 이동만 했다.
    /// 실제 플레이는 시선이 축에 딱 맞지 않으므로 각도를 바꿔가며 검사한다.
    /// </summary>
    public class CharacterSizeTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        VoxelWorld world;
        FirstPersonController controller;
        CharacterController cc;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            world = bootstrap.World;
            controller = bootstrap.PlayerController;
            cc = controller.GetComponent<CharacterController>();
            controller.enabled = false;     // 배치모드엔 키보드가 없다. Move 는 테스트가 직접 부른다.
            bootstrap.Miner.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        // --- 1~4. 실측값 ---

        [UnityTest]
        public IEnumerator CharacterController_실측값을_출력한다()
        {
            yield return null;

            var sb = new StringBuilder();
            PlayerDiagnostics.AppendControllerSection(sb, cc);
            Debug.Log("[검증] CharacterController 런타임 실측\n" + sb);

            float effectiveWidth = cc.radius * 2f + cc.skinWidth * 2f;
            float effectiveHeight = cc.height + cc.skinWidth * 2f;

            // 목표: 유효 폭 0.8m 이하, 유효 높이 1.9m 이하
            Assert.LessOrEqual(effectiveWidth, 0.8f,
                $"유효 폭 {effectiveWidth:0.000}m 가 목표(0.8m)를 넘는다. 1칸 폭 통로를 지나가기 어렵다");
            Assert.LessOrEqual(effectiveHeight, 1.9f,
                $"유효 높이 {effectiveHeight:0.000}m 가 목표(1.9m)를 넘는다. 2칸 높이 통로를 지나가기 어렵다");
        }

        // --- 5. 실제 Move 기반 통로 통과 (각도별) ---

        /// <summary>1칸 폭 x 2칸 높이 통로를 파고 그 안에 플레이어를 세운다.</summary>
        void DigCorridorAndPlace(int startX, int z, int floorDepth, int length)
        {
            int floorY = WorldSettings.YOfDepth(floorDepth);
            for (int i = 0; i <= length; i++)
            {
                CellStage.ClearCell(world, new Vector3Int(startX + i, floorY + 1, z));
                CellStage.ClearCell(world, new Vector3Int(startX + i, floorY + 2, z));
            }
            world.FlushDirtyChunks();

            cc.enabled = false;
            controller.transform.position = new Vector3(startX + 0.5f, floorY + 1f, z + 0.5f);
            controller.transform.rotation = Quaternion.identity;
            cc.enabled = true;
            Physics.SyncTransforms();
        }

        /// <summary>
        /// **진짜 FirstPersonController.Tick** 을 매 프레임 부른다 (이동식을 베끼지 않는다 — 입력만 대신 준다).
        /// yawDegrees 만큼 몸을 돌린 뒤 그 정면(transform.forward)으로 전진한다.
        /// </summary>
        IEnumerator DriveForward(float yawDegrees, int frames, System.Action<float, CollisionFlags, string> onDone)
        {
            controller.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            Physics.SyncTransforms();

            Vector3 start = controller.transform.position;
            var flags = CollisionFlags.None;

            for (int i = 0; i < frames; i++)
            {
                controller.Tick(Vector2.up, false, false, false, 1f / 60f);
                flags = cc.collisionFlags;
                yield return null;
            }

            Vector3 end = controller.transform.position;
            // 통로는 +X 방향이므로 진행량은 x 증가분으로 잰다.
            float advanced = end.x - start.x;
            onDone(advanced, flags, $"({end.x:0.00}, {end.y:0.00}, {end.z:0.00})");
        }

        /// <summary>
        /// 원시 CharacterController.Move 로 전진한다 (이동식 복사본). Tick 은 매 틱 stepOffset 을 머리 위 여유에 맞춰 덮어쓰므로
        /// "stepOffset 값에 따른 전진량" 을 값마다 비교하려면 Tick 을 거치지 않는 이 경로가 필요하다.
        /// </summary>
        IEnumerator DriveForwardRaw(float yawDegrees, int frames, System.Action<float, CollisionFlags, string> onDone)
        {
            controller.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            Physics.SyncTransforms();

            const float speed = 4.5f;
            const float gravity = -22f;
            float vertical = -2f;
            Vector3 start = controller.transform.position;
            var flags = CollisionFlags.None;

            for (int i = 0; i < frames; i++)
            {
                vertical += gravity * (1f / 60f);
                if (cc.isGrounded && vertical < 0f) vertical = -2f;

                Vector3 planar = controller.transform.forward * speed;
                flags = cc.Move((planar + Vector3.up * vertical) * (1f / 60f));
                yield return null;
            }

            Vector3 end = controller.transform.position;
            float advanced = end.x - start.x;
            onDone(advanced, flags, $"({end.x:0.00}, {end.y:0.00}, {end.z:0.00})");
        }

        [UnityTest]
        public IEnumerator 실제_Move로_1칸폭_통로를_각도별로_전진한다()
        {
            // 통로는 +X 로 8칸. yaw 0 = +Z 를 보는 상태이므로 +X 를 보려면 yaw 90 이다.
            var yaws = new[] { 90f, 85f, 75f, 60f, 45f };
            var report = new StringBuilder("[검증] 실제 CharacterController.Move 로 1칸 폭 x 2칸 높이 통로 전진\n");
            report.AppendLine($"        캡슐 유효 폭 {cc.radius * 2f + cc.skinWidth * 2f:0.000}m / " +
                              $"유효 높이 {cc.height + cc.skinWidth * 2f:0.000}m, 통로 8칸(8m), 120프레임(2초)");
            var failures = new List<string>();

            int z = 20;
            foreach (float yaw in yaws)
            {
                DigCorridorAndPlace(20, z, 6, 8);
                yield return new WaitForFixedUpdate();

                float advanced = 0f;
                CollisionFlags flags = CollisionFlags.None;
                string endPos = "";
                yield return DriveForward(yaw, 120, (a, f, e) => { advanced = a; flags = f; endPos = e; });

                // yaw 90 이 +X 정면이다. 그보다 틀어지면 전진 성분이 cos(각도차) 만큼 줄어든다.
                float offAxis = Mathf.Abs(90f - yaw);
                report.AppendLine($"        yaw {yaw,3:0}도 (축에서 {offAxis,2:0}도 틀어짐): " +
                                  $"x 전진 {advanced:0.00}m, 종료 {endPos}, collisionFlags={flags}");

                // 벽에 갈려도 최소한 앞으로는 가야 한다. 완전히 못 가면 그게 버그다.
                if (advanced < 1.0f)
                    failures.Add($"yaw {yaw:0}도 → 전진 {advanced:0.00}m");

                z += 6;
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, $"1칸 폭 통로에서 전진하지 못한 각도: {string.Join(" / ", failures)}");
        }

        [UnityTest]
        public IEnumerator 실제_Move로_1칸폭_통로_중앙에서_벗어나_있어도_전진한다()
        {
            // 실제 플레이에서는 통로 중앙에 딱 서 있지 않다. 벽에 붙은 상태에서 출발해 본다.
            var offsets = new[] { 0.5f, 0.35f, 0.28f, 0.72f, 0.65f };
            var report = new StringBuilder("[검증] 통로 중앙에서 벗어난 위치에서 실제 Move 전진\n");
            var failures = new List<string>();

            int z = 20;
            foreach (float offset in offsets)
            {
                DigCorridorAndPlace(20, z, 6, 8);
                int floorY = WorldSettings.YOfDepth(6);

                cc.enabled = false;
                controller.transform.position = new Vector3(20.5f, floorY + 1f, z + offset);
                cc.enabled = true;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                float advanced = 0f;
                CollisionFlags flags = CollisionFlags.None;
                string endPos = "";
                yield return DriveForward(90f, 120, (a, f, e) => { advanced = a; flags = f; endPos = e; });

                report.AppendLine($"        z 오프셋 {offset:0.00} (벽에서 {Mathf.Min(offset, 1f - offset):0.00}m): " +
                                  $"x 전진 {advanced:0.00}m, 종료 {endPos}, collisionFlags={flags}");

                if (advanced < 1.0f) failures.Add($"오프셋 {offset:0.00} → 전진 {advanced:0.00}m");
                z += 6;
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, $"통로에서 전진하지 못한 시작 위치: {string.Join(" / ", failures)}");
        }

        [UnityTest]
        public IEnumerator stepOffset_값에_따른_전진량을_비교한다()
        {
            // CharacterController 는 전진 전에 stepOffset 만큼 위로 쓸어올린다.
            // 2칸 통로의 천장 여유는 (2.0 - 유효높이) 뿐이라, stepOffset 이 그보다 크면
            // 그 up-sweep 이 매 프레임 천장에 막힌다. 실제로 전진량이 줄어드는지 잰다.
            float headroom = 2f - (cc.height + cc.skinWidth * 2f);
            var values = new[] { 0.5f, 0.3f, 0.15f, 0.1f, 0.05f };

            var report = new StringBuilder("[검증] stepOffset 별 전진량 (1칸 폭 x 2칸 높이 통로 8칸, 120프레임)" + System.Environment.NewLine);
            report.AppendLine($"        2칸 통로 천장 여유 = {headroom:0.000} m");

            int z = 20;
            float baseline = -1f;
            foreach (float step in values)
            {
                DigCorridorAndPlace(20, z, 6, 8);
                cc.stepOffset = step;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                float advanced = 0f;
                CollisionFlags flags = CollisionFlags.None;
                string endPos = "";
                yield return DriveForwardRaw(90f, 120, (a, f, e) => { advanced = a; flags = f; endPos = e; });

                if (baseline < 0f) baseline = advanced;
                report.AppendLine($"        stepOffset {step:0.00} ({(step > headroom ? "천장 여유 초과" : "여유 안쪽    ")}): " +
                                  $"전진 {advanced:0.00}m, collisionFlags={flags}, 종료 {endPos}");
                z += 6;
            }

            // 비교: 진짜 Tick (stepOffset 을 머리 위 여유에 맞춰 스스로 정한다)
            {
                DigCorridorAndPlace(20, z, 6, 8);
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                float advanced = 0f;
                CollisionFlags flags = CollisionFlags.None;
                string endPos = "";
                yield return DriveForward(90f, 120, (a, f, e) => { advanced = a; flags = f; endPos = e; });
                report.AppendLine($"        진짜 Tick(동적 stepOffset, 끝난 뒤 {cc.stepOffset:0.00}): 전진 {advanced:0.00}m, collisionFlags={flags}, 종료 {endPos}");
                Assert.Greater(advanced, 7f, "진짜 Tick 으로 1칸 폭 x 2칸 높이 통로 8칸을 지나지 못했다");
            }

            cc.stepOffset = controller.stepOffset;   // 컨트롤러 설정값으로 되돌린다
            Debug.Log(report.ToString());
        }

        [UnityTest]
        public IEnumerator 청크_경계를_넘는_통로에서도_실제_Move로_전진한다()
        {
            // 통로 바닥이 서로 다른 MeshCollider 두 개로 나뉘는 지점.
            // 이음매에서 stepOffset 이 계단으로 오인하면 전진이 끊길 수 있다.
            int floorY = WorldSettings.YOfDepth(6);
            int z = 20;
            for (int x = 26; x <= 40; x++)          // x = 32 청크 경계를 가로지른다
            {
                CellStage.ClearCell(world, new Vector3Int(x, floorY + 1, z));
                CellStage.ClearCell(world, new Vector3Int(x, floorY + 2, z));
            }
            world.FlushDirtyChunks();

            cc.enabled = false;
            controller.transform.position = new Vector3(26.5f, floorY + 1f, z + 0.5f);
            cc.enabled = true;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            float advanced = 0f;
            CollisionFlags flags = CollisionFlags.None;
            string endPos = "";
            yield return DriveForward(90f, 180, (a, f, e) => { advanced = a; flags = f; endPos = e; });

            Debug.Log("[검증] 청크 경계(x=32) 를 넘는 통로에서 실제 Move 전진" + System.Environment.NewLine +
                      $"        x 26.5 에서 출발, 전진 {advanced:0.00}m, 종료 {endPos}, collisionFlags={flags}");

            Assert.Greater(advanced, 6f, "청크 경계를 넘어가지 못했다 (이음매에서 걸린다)");
        }

        [UnityTest]
        public IEnumerator 실제_Move로_직각_모퉁이를_돌_수_있다()
        {
            // 1칸 폭 통로에서 직각으로 꺾는 것은 폭 여유가 빠듯하면 실패한다.
            int floorY = WorldSettings.YOfDepth(6);
            int z = 20;

            for (int x = 20; x <= 26; x++)
            {
                CellStage.ClearCell(world, new Vector3Int(x, floorY + 1, z));
                CellStage.ClearCell(world, new Vector3Int(x, floorY + 2, z));
            }
            for (int zz = z; zz <= z + 6; zz++)
            {
                CellStage.ClearCell(world, new Vector3Int(26, floorY + 1, zz));
                CellStage.ClearCell(world, new Vector3Int(26, floorY + 2, zz));
            }
            world.FlushDirtyChunks();

            cc.enabled = false;
            controller.transform.position = new Vector3(20.5f, floorY + 1f, z + 0.5f);
            cc.enabled = true;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            float dummy = 0f;
            CollisionFlags flags = CollisionFlags.None;
            string endPos = "";
            yield return DriveForward(90f, 100, (a, f, e) => { dummy = a; flags = f; endPos = e; });   // +X 로 직진
            Vector3 corner = controller.transform.position;

            yield return DriveForward(0f, 100, (a, f, e) => { dummy = a; flags = f; endPos = e; });    // +Z 로 꺾기
            Vector3 end = controller.transform.position;
            float turnedDistance = end.z - corner.z;

            Debug.Log($"[검증] 1칸 폭 직각 모퉁이\n" +
                      $"        모퉁이 도달 위치 ({corner.x:0.00}, {corner.y:0.00}, {corner.z:0.00})\n" +
                      $"        꺾은 뒤 z 전진 {turnedDistance:0.00}m, 종료 {endPos}, collisionFlags={flags}");

            Assert.Greater(corner.x, 25f, "모퉁이까지 가지 못했다");
            Assert.Greater(turnedDistance, 1.0f, "1칸 폭 통로에서 직각으로 꺾지 못한다");
        }
    }
}
