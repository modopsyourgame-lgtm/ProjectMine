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
    /// 천장 높이가 "바뀌는 경계"에서 전진이 막히는 문제 재현.
    ///
    /// 지금까지의 테스트가 전부 통과한 이유는 균일한 2칸 통로만 검사했기 때문이다.
    /// CharacterController 는 전진 전에 stepOffset 만큼 위로 스윕하는데,
    /// 천장이 3칸에서 2칸으로 낮아지는 지점에서 그 스윕이 천장 턱에 걸린다.
    ///
    /// 모든 이동은 실제 characterController.Move() 를 매 프레임 호출한다.
    /// </summary>
    public class CeilingTransitionTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        VoxelWorld world;
        FirstPersonController controller;
        CharacterController cc;

        const float Speed = 4.5f;
        const float Gravity = -22f;
        const float Dt = 1f / 60f;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            world = bootstrap.World;
            controller = bootstrap.PlayerController;
            cc = controller.GetComponent<CharacterController>();
            controller.enabled = false;    // 배치모드엔 키보드가 없다. Move 는 테스트가 직접 부른다.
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

        // --- 지형 만들기 ---

        /// <summary>
        /// x 축을 따라 칸마다 천장 높이를 지정해서 판다.
        /// ceilingHeights[i] 가 3 이면 startX+i 칸의 바닥 위로 3칸(3m)이 비어 있다.
        /// </summary>
        void BuildCeilingProfile(int[] ceilingHeights, int startX, int z, int floorDepth)
        {
            int floorY = WorldSettings.YOfDepth(floorDepth);
            for (int i = 0; i < ceilingHeights.Length; i++)
            for (int level = 1; level <= ceilingHeights[i]; level++)
                world.SetBlock(startX + i, floorY + level, z, BlockType.Air);

            world.FlushDirtyChunks();

            cc.enabled = false;
            controller.transform.position = new Vector3(startX + 0.5f, floorY + 1f, z + 0.5f);
            controller.transform.rotation = Quaternion.Euler(0f, 90f, 0f);   // +X 를 본다
            cc.enabled = true;
            Physics.SyncTransforms();
        }

        struct WalkResult
        {
            public int FramesToTarget;      // 목표 x 에 도달한 프레임 수. 못 가면 -1
            public float Advanced;
            public CollisionFlags Flags;
            public Vector3 End;
        }

        /// <summary>실제 Move 를 매 프레임 부르며 +X 로 걷는다.</summary>
        IEnumerator Walk(int maxFrames, float targetX, System.Action<WalkResult> onDone, bool holdJump = false)
        {
            float vertical = -2f;
            Vector3 start = controller.transform.position;
            var result = new WalkResult { FramesToTarget = -1, Flags = CollisionFlags.None };

            for (int frame = 0; frame < maxFrames; frame++)
            {
                if (cc.isGrounded)
                {
                    if (vertical < 0f) vertical = -2f;
                    // holdJump 은 스페이스를 계속 누르고 있는 상황이다.
                    // 한 번만 뛰면 턱에 닿기 전에 착지해 버려서 턱 오르기 검증이 안 된다.
                    if (holdJump) vertical = Mathf.Sqrt(-2f * Gravity * controller.jumpHeight);
                }
                vertical += Gravity * Dt;

                Vector3 planar = controller.transform.forward * Speed;
                result.Flags = cc.Move((planar + Vector3.up * vertical) * Dt);
                yield return null;

                if (result.FramesToTarget < 0 && controller.transform.position.x >= targetX)
                    result.FramesToTarget = frame + 1;
            }

            result.End = controller.transform.position;
            result.Advanced = result.End.x - start.x;
            onDone(result);
        }

        static string Fmt(Vector3 v) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";

        /// <summary>막힘 없이 걸었을 때 필요한 최소 프레임 수. 여기에 여유를 곱해 판정한다.</summary>
        static int IdealFrames(float distance) => Mathf.CeilToInt(distance / (Speed * Dt));

        // --- 1. 3칸 → 2칸 (핵심 재현) ---

        [UnityTest]
        public IEnumerator 천장이_3칸에서_2칸으로_낮아지는_경계를_통과한다()
        {
            // x 20~24 는 천장 3칸(갱도 입구 같은 넓은 공간), x 25~34 는 천장 2칸(좁은 갱도)
            var profile = new int[15];
            for (int i = 0; i < profile.Length; i++) profile[i] = i < 5 ? 3 : 2;

            BuildCeilingProfile(profile, 20, 20, 6);
            yield return new WaitForFixedUpdate();

            const float targetX = 30.5f;                  // 경계(25)를 5칸 이상 지나야 통과로 본다
            int ideal = IdealFrames(targetX - 20.5f);     // 막힘 없으면 약 134프레임
            WalkResult r = default;
            yield return Walk(600, targetX, x => r = x);

            Debug.Log($"[검증] 천장 3칸 → 2칸 경계 통과 (stepOffset={cc.stepOffset:0.00}, " +
                      $"유효높이={cc.height + cc.skinWidth * 2f:0.00}, 2칸 천장여유={2f - (cc.height + cc.skinWidth * 2f):0.00})\n" +
                      $"        이상적 소요 {ideal}프레임 / 실제 " +
                      $"{(r.FramesToTarget < 0 ? "600프레임 안에 도달 실패" : r.FramesToTarget + "프레임")}\n" +
                      $"        전진 {r.Advanced:0.00}m, 종료 {Fmt(r.End)}, collisionFlags={r.Flags}");

            Assert.GreaterOrEqual(r.FramesToTarget, 0, "3칸→2칸 경계를 600프레임(10초) 안에 통과하지 못했다");
            Assert.LessOrEqual(r.FramesToTarget, Mathf.CeilToInt(ideal * 1.25f),
                $"경계 통과가 이상적({ideal}프레임)의 1.25배를 넘게 걸렸다 ({r.FramesToTarget}프레임). 천장 턱에 걸리고 있다");
        }

        // --- 2. 2칸 → 3칸 (반대 방향) ---

        [UnityTest]
        public IEnumerator 천장이_2칸에서_3칸으로_높아지는_경계를_통과한다()
        {
            var profile = new int[15];
            for (int i = 0; i < profile.Length; i++) profile[i] = i < 5 ? 2 : 3;

            BuildCeilingProfile(profile, 20, 26, 6);
            yield return new WaitForFixedUpdate();

            const float targetX = 30.5f;
            int ideal = IdealFrames(targetX - 20.5f);
            WalkResult r = default;
            yield return Walk(600, targetX, x => r = x);

            Debug.Log($"[검증] 천장 2칸 → 3칸 경계 통과\n" +
                      $"        이상적 {ideal}프레임 / 실제 " +
                      $"{(r.FramesToTarget < 0 ? "도달 실패" : r.FramesToTarget + "프레임")}, " +
                      $"전진 {r.Advanced:0.00}m, collisionFlags={r.Flags}");

            Assert.GreaterOrEqual(r.FramesToTarget, 0, "2칸→3칸 경계를 통과하지 못했다");
            Assert.LessOrEqual(r.FramesToTarget, Mathf.CeilToInt(ideal * 1.25f), $"경계 통과가 이상적({ideal})의 1.25배를 넘게 걸렸다 ({r.FramesToTarget}프레임)");
        }

        // --- 3. 계단식 천장 ---

        [UnityTest]
        public IEnumerator 천장이_계단식으로_오르내려도_통과한다()
        {
            // 3,3,2,2,4,4,2,2,3,3,2,2,3,3,3 — 경계를 6번 넘는다
            var profile = new[] { 3, 3, 2, 2, 4, 4, 2, 2, 3, 3, 2, 2, 3, 3, 3 };

            BuildCeilingProfile(profile, 20, 32, 6);
            yield return new WaitForFixedUpdate();

            const float targetX = 33.5f;
            int ideal = IdealFrames(targetX - 20.5f);
            WalkResult r = default;
            yield return Walk(900, targetX, x => r = x);

            Debug.Log($"[검증] 천장 계단식 (3,3,2,2,4,4,2,2,3,3,2,2,3,3,3) 통과\n" +
                      $"        이상적 {ideal}프레임 / 실제 " +
                      $"{(r.FramesToTarget < 0 ? "도달 실패" : r.FramesToTarget + "프레임")}, " +
                      $"전진 {r.Advanced:0.00}m, collisionFlags={r.Flags}");

            Assert.GreaterOrEqual(r.FramesToTarget, 0, "계단식 천장 구간을 통과하지 못했다");
            Assert.LessOrEqual(r.FramesToTarget, Mathf.CeilToInt(ideal * 1.25f), $"계단식 천장에서 이상적({ideal})의 1.25배를 넘게 걸렸다 ({r.FramesToTarget}프레임)");
        }

        // --- 4. 부작용: 1블록 턱 ---

        [UnityTest]
        public IEnumerator 지상_1블록_턱은_걸어서는_못_오르고_점프로_오를_수_있다()
        {
            // 지표면(깊이 0)에 1칸 깊이 구덩이를 파고, 그 안에서 밖으로 나오는 상황.
            // 구덩이 바닥에서 지표면까지가 딱 1블록 턱이고 머리 위는 하늘이라 천장 제약이 없다.
            int pitY = WorldSettings.YOfDepth(0);   // y = -1
            for (int x = 20; x <= 23; x++)
            for (int zz = 38; zz <= 41; zz++)
                world.SetBlock(x, pitY, zz, BlockType.Air);
            world.FlushDirtyChunks();

            // 걸어서 시도
            cc.enabled = false;
            controller.transform.position = new Vector3(20.5f, pitY, 39.5f);
            controller.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            cc.enabled = true;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            WalkResult walkOnly = default;
            yield return Walk(180, 24.5f, x => walkOnly = x);
            float walkY = controller.transform.position.y;

            // 점프해서 시도
            cc.enabled = false;
            controller.transform.position = new Vector3(20.5f, pitY, 39.5f);
            cc.enabled = true;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            WalkResult withJump = default;
            yield return Walk(180, 24.5f, x => withJump = x, holdJump: true);
            float jumpY = controller.transform.position.y;

            Debug.Log($"[검증] 지상 1블록 턱 (구덩이 바닥 y={pitY} → 지표면 y=0), " +
                      $"stepOffset={cc.stepOffset:0.00}, 점프 높이={controller.jumpHeight:0.00}m\n" +
                      $"        걷기만: 최종 y={walkY:0.00}, 전진 {walkOnly.Advanced:0.00}m → " +
                      $"{(walkY > -0.3f ? "올라감" : "못 올라감")}\n" +
                      $"        점프:   최종 y={jumpY:0.00}, 전진 {withJump.Advanced:0.00}m → " +
                      $"{(jumpY > -0.3f ? "올라감" : "못 올라감")}");

            Assert.Greater(jumpY, -0.3f,
                "점프로도 1블록 턱을 못 오른다. 점프 높이가 부족하다");
        }

        // --- 5. 부작용: 엎드리기 높이와 반지름 ---

        [UnityTest]
        public IEnumerator 엎드리기_높이가_반지름과_모순되지_않는다()
        {
            yield return null;

            float standHeight = controller.standHeight;
            float proneHeight = controller.proneHeight;
            float radius = controller.radius;
            float eyeOffset = controller.eyeOffset;

            // Unity 는 height 를 최소 2*radius 로 강제한다. 실제로 얼마로 들어가는지 넣어서 읽는다.
            cc.height = proneHeight;
            float appliedProne = cc.height;
            cc.height = standHeight;

            Debug.Log($"[검증] 캡슐 치수 관계\n" +
                      $"        서 있음 {standHeight:0.00}m, 엎드림 {proneHeight:0.00}m, 반지름 {radius:0.00}m\n" +
                      $"        Unity 최소 높이(2*radius) = {radius * 2f:0.00}m\n" +
                      $"        엎드림 높이 대입 결과 = {appliedProne:0.00}m " +
                      $"{(Mathf.Approximately(appliedProne, proneHeight) ? "(그대로 적용됨)" : "(Unity 가 보정함)")}\n" +
                      $"        눈높이: 서 있음 {standHeight - eyeOffset:0.00}m / 엎드림 {proneHeight - eyeOffset:0.00}m\n" +
                      $"        엎드림 유효 높이 {proneHeight + cc.skinWidth * 2f:0.00}m → 1칸(1.0m) 통로 " +
                      $"{(proneHeight + cc.skinWidth * 2f < 1f ? "통과 가능" : "통과 불가")}");

            Assert.GreaterOrEqual(proneHeight, radius * 2f,
                $"엎드리기 높이({proneHeight:0.00})가 Unity 최소치(2*radius={radius * 2f:0.00}) 보다 작다");
            Assert.Greater(proneHeight - eyeOffset, 0f, "엎드렸을 때 눈높이가 0 이하다");
            Assert.Less(proneHeight + cc.skinWidth * 2f, 1f,
                "엎드려도 1칸 높이 통로를 지나갈 수 없다");
            Assert.Greater(standHeight - eyeOffset, 0f, "서 있을 때 눈높이가 0 이하다");
            Assert.Less(eyeOffset, standHeight,
                "eyeOffset 이 키보다 크다. 카메라가 발밑 아래로 내려간다");
        }
    }
}
