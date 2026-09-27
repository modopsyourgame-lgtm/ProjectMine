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
    /// "2칸 높이로 팠는데 앞으로 못 간다" 재현 시도.
    ///
    /// 이전 ChunkColliderTests 는 전부 통과했는데 사용자 환경에서는 재현된다.
    /// 테스트가 실제 상황을 재현하지 못한다는 뜻이므로 차이를 좁힌다:
    ///   1. 굴착 경로 — VoxelEdit/직접 SetBlock 이 아니라 PlayerMiner 좌클릭 홀드 경로로 판다
    ///   2. 블록 종류 — 깊이 0~3(Dirt) 과 깊이 4~9(WeakStone) 을 나란히 비교
    ///   3. 검증 방식 — 정적 CheckCapsule 이 아니라 CharacterController 로 실제 이동
    ///
    /// 참고: VoxelEdit.CarveBox / PlayerMiner / 테스트 모두 결국 VoxelWorld.SetBlock 하나로 수렴한다.
    /// 굴착 함수 자체는 경로에 따라 다르지 않다.
    /// </summary>
    public class TunnelTraversalTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        VoxelWorld world;
        FirstPersonController controller;
        CharacterController characterController;
        PlayerMiner miner;
        Transform camT;

        const float CapsuleRadius = 0.35f;
        const float CapsuleHeight = 1.7f;   // FirstPersonController.standHeight 와 맞춘다

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;

            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            world = bootstrap.World;
            controller = bootstrap.PlayerController;
            characterController = controller.GetComponent<CharacterController>();
            miner = bootstrap.Miner;
            camT = bootstrap.PlayerCamera.transform;

            // 입력 디바이스가 없는 배치모드라 컨트롤러/미너의 Update 는 끄고 직접 구동한다.
            controller.enabled = false;
            miner.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        // --- 공통 헬퍼 ---

        /// <summary>깊이 floorDepth 의 블록 윗면에 플레이어를 세운다. 서 있을 공간(2칸)을 먼저 판다.</summary>
        void PlacePlayerStandingAt(int x, int z, int floorDepth)
        {
            int floorY = WorldSettings.YOfDepth(floorDepth);
            world.SetBlock(x, floorY + 1, z, BlockType.Air);   // 다리 칸
            world.SetBlock(x, floorY + 2, z, BlockType.Air);   // 머리 칸
            world.FlushDirtyChunks();

            characterController.enabled = false;
            controller.transform.position = new Vector3(x + 0.5f, floorY + 1f, z + 0.5f);
            characterController.enabled = true;
            Physics.SyncTransforms();
        }

        /// <summary>해당 발 위치에 캡슐을 놓았을 때 겹치는 콜라이더가 있는가. 플레이어 자신은 제외한다.</summary>
        bool CapsuleBlocked(Vector3 feet, out string blockers)
        {
            Vector3 bottom = feet + Vector3.up * CapsuleRadius;
            Vector3 top = feet + Vector3.up * (CapsuleHeight - CapsuleRadius);
            var hits = Physics.OverlapCapsule(bottom, top, CapsuleRadius * 0.98f, ~0, QueryTriggerInteraction.Ignore);

            Transform self = controller.transform;
            var names = new List<string>();
            foreach (var c in hits)
            {
                if (c == null) continue;
                if (c.transform == self || c.transform.IsChildOf(self)) continue;
                names.Add(c.gameObject.name);
            }
            blockers = string.Join(", ", names);
            return names.Count > 0;
        }

        // --- 1. 깊이(블록 종류)별 2칸 통로 정적 검사 ---

        [UnityTest]
        public IEnumerator 깊이별_2칸_높이_통로를_캡슐이_통과할_수_있다()
        {
            // 사용자 보고: 깊이 0~3(흙)은 정상, 깊이 5~6(약한 돌)은 막힘.
            var cases = new (int floorDepth, string label)[]
            {
                (3, "깊이 3 바닥 / 통로 깊이 1~2 (Dirt)"),
                (6, "깊이 6 바닥 / 통로 깊이 4~5 (WeakStone)"),
                (9, "깊이 9 바닥 / 통로 깊이 7~8 (WeakStone)"),
                (20, "깊이 20 바닥 / 통로 깊이 18~19 (HardStone)"),
            };

            var report = new StringBuilder("[검증] 깊이별 2칸 높이 수평 통로 캡슐 통과\n");
            var failures = new List<string>();

            int z = 20;
            foreach (var (floorDepth, label) in cases)
            {
                int floorY = WorldSettings.YOfDepth(floorDepth);
                var corridor = new List<Vector3Int>();
                for (int x = 20; x <= 30; x++)
                {
                    corridor.Add(new Vector3Int(x, floorY + 1, z));
                    corridor.Add(new Vector3Int(x, floorY + 2, z));
                }
                foreach (var b in corridor) world.SetBlock(b, BlockType.Air);
                world.FlushDirtyChunks();
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                int blocked = 0;
                string firstBlocker = "";
                for (int x = 20; x <= 30; x++)
                {
                    var feet = new Vector3(x + 0.5f, floorY + 1f, z + 0.5f);
                    if (CapsuleBlocked(feet, out string names))
                    {
                        blocked++;
                        if (firstBlocker.Length == 0) firstBlocker = $"x={x} → {names}";
                    }
                }

                report.AppendLine($"        {label}: 11칸 중 막힌 칸 {blocked}개" +
                                  (blocked > 0 ? $"  첫 막힘 {firstBlocker}" : ""));
                if (blocked > 0) failures.Add(label);

                z += 6;   // 다음 케이스는 다른 줄에서
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, $"2칸 높이로 팠는데 캡슐이 막히는 깊이가 있다: {string.Join(" / ", failures)}");
        }

        // --- 2. PlayerMiner 굴착 경로로 판 통로 ---

        [UnityTest]
        public IEnumerator PlayerMiner_굴착_경로로_판_통로도_통과할_수_있다()
        {
            var report = new StringBuilder("[검증] PlayerMiner 좌클릭 홀드 경로로 굴착 후 통과 검사\n");
            var failures = new List<string>();

            var cases = new (int floorDepth, string label)[]
            {
                (3, "깊이 3 바닥 (Dirt 구간)"),
                (6, "깊이 6 바닥 (WeakStone 구간)"),
            };

            int z = 40;
            foreach (var (floorDepth, label) in cases)
            {
                int x = 20;
                PlacePlayerStandingAt(x, z, floorDepth);
                int floorY = WorldSettings.YOfDepth(floorDepth);
                miner.pickaxe = PickaxeTier.Steel;   // 굴착 시간을 짧게 해서 테스트를 빨리 끝낸다

                var dug = new List<Vector3Int>();

                // 정면(+X) 2칸을 다리 높이 / 머리 높이 순서로 조준해서 실제로 캔다.
                for (int step = 1; step <= 2; step++)
                for (int level = 1; level <= 2; level++)
                {
                    var target = new Vector3Int(x + step, floorY + level, z);
                    Vector3 aimFrom = new Vector3(x + 0.5f, floorY + level + 0.5f, z + 0.5f);
                    camT.position = aimFrom;
                    camT.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up);

                    // 좌클릭 홀드를 시간 단위로 재현
                    bool broken = false;
                    for (int frame = 0; frame < 240 && !broken; frame++)
                    {
                        miner.Tick(true, 1f / 60f);
                        yield return null;
                        broken = !BlockDatabase.IsSolid(world.GetBlock(target));
                    }

                    if (broken) dug.Add(target);
                    else report.AppendLine($"        !! {target} 를 240프레임 안에 캐지 못했다");
                }

                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                int blocked = 0;
                string firstBlocker = "";
                for (int step = 1; step <= 2; step++)
                {
                    var feet = new Vector3(x + step + 0.5f, floorY + 1f, z + 0.5f);
                    if (CapsuleBlocked(feet, out string names))
                    {
                        blocked++;
                        if (firstBlocker.Length == 0) firstBlocker = $"{step}칸 앞 → {names}";
                    }
                }

                report.AppendLine($"        {label}: PlayerMiner 로 {dug.Count}블록 굴착, " +
                                  $"정면 2칸 중 막힌 칸 {blocked}개" + (blocked > 0 ? $"  {firstBlocker}" : ""));
                if (blocked > 0) failures.Add(label);

                z += 6;
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, $"PlayerMiner 경로로 팠는데 막히는 구간이 있다: {string.Join(" / ", failures)}");
        }

        // --- 3. 실제 이동 ---

        [UnityTest]
        public IEnumerator 정면_2칸을_파고_실제로_전진할_수_있다()
        {
            var report = new StringBuilder("[검증] 정면 2칸 굴착 후 CharacterController 실제 전진\n");
            var failures = new List<string>();

            var cases = new (int floorDepth, string label)[]
            {
                (3, "깊이 3 바닥 (통로 깊이 1~2, Dirt)"),
                (6, "깊이 6 바닥 (통로 깊이 4~5, WeakStone)"),
                (9, "깊이 9 바닥 (통로 깊이 7~8, WeakStone)"),
            };

            // z 는 반드시 맵 범위(0~63) 안이어야 한다. 벗어나면 콜라이더가 없어 플레이어가 그냥 떨어지고,
            // "전진 거리"가 커져서 테스트가 엉뚱하게 통과한다.
            int z = 20;
            foreach (var (floorDepth, label) in cases)
            {
                Assert.Less(z, WorldSettings.SizeZ, "테스트 좌표가 맵 밖으로 나갔다");
                int x = 20;
                PlacePlayerStandingAt(x, z, floorDepth);
                int floorY = WorldSettings.YOfDepth(floorDepth);

                // 정면 4칸을 다리+머리 두 층 모두 판다 (2칸 높이 통로)
                for (int step = 1; step <= 4; step++)
                {
                    world.SetBlock(x + step, floorY + 1, z, BlockType.Air);
                    world.SetBlock(x + step, floorY + 2, z, BlockType.Air);
                }
                world.FlushDirtyChunks();
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                float startX = controller.transform.position.x;

                // FirstPersonController.Move 와 같은 방식으로 직접 구동한다
                // (배치모드에는 키보드가 없어 컴포넌트의 Update 로는 이동 입력이 안 들어온다)
                const float speed = 4.5f;
                const float gravity = -22f;
                float vertical = -2f;
                for (int frame = 0; frame < 120; frame++)
                {
                    vertical += gravity * (1f / 60f);
                    if (characterController.isGrounded && vertical < 0f) vertical = -2f;
                    characterController.Move((Vector3.right * speed + Vector3.up * vertical) * (1f / 60f));
                    yield return null;
                }

                Vector3 end = controller.transform.position;
                float advanced = end.x - startX;

                report.AppendLine($"        {label}: 전진 거리 {advanced:0.00}m " +
                                  $"(시작 x={startX:0.00} → 끝 x={end.x:0.00}, y={end.y:0.00})");

                if (advanced < 2.5f)
                {
                    failures.Add($"{label} (전진 {advanced:0.00}m)");
                    report.AppendLine($"        !! 2칸 높이로 팠는데 {advanced:0.00}m 밖에 못 갔다");
                }
                if (end.y < floorY)
                {
                    failures.Add($"{label} (바닥을 뚫고 y={end.y:0.00} 까지 떨어짐)");
                    report.AppendLine($"        !! 통로 바닥(y={floorY + 1}) 아래로 떨어졌다");
                }

                z += 6;
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, $"2칸 통로에서 전진하지 못한 구간: {string.Join(" / ", failures)}");
        }

        // --- 4. 재현: 눈높이에서 수평으로만 조준하면 다리 칸이 안 파인다 ---

        /// <summary>
        /// 사용자 증상("파냈는데 앞으로 못 간다")의 재현이다.
        ///
        /// 발바닥 y=F 에 서면 다리는 블록층 y=F, 머리는 y=F+1 을 차지한다.
        /// 눈은 F+1.65 이므로 항상 **머리층 안**에 있다.
        /// 따라서 정확히 수평으로 조준하면 레이가 머리층만 훑고, 다리층은 건드리지 않는다.
        /// 화면에는 터널이 뚫려 보이지만 다리가 막혀 전진이 안 된다.
        ///
        /// 지금은 이 동작을 "현재 동작"으로 고정해 둔다. 고치기로 하면 이 테스트를 뒤집어야 한다.
        /// </summary>
        [UnityTest]
        public IEnumerator 재현_눈높이_수평조준만으로는_다리칸이_안_파인다()
        {
            int x = 20, z = 58, floorDepth = 6;
            PlacePlayerStandingAt(x, z, floorDepth);
            int floorY = WorldSettings.YOfDepth(floorDepth);

            // 눈높이에서 정확히 수평으로만 조준한 채 계속 캔다 (플레이어가 실제로 하기 쉬운 행동)
            miner.pickaxe = PickaxeTier.Steel;
            camT.position = controller.transform.position + Vector3.up * controller.EyeHeight;
            camT.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up);

            for (int frame = 0; frame < 600; frame++)
            {
                miner.Tick(true, 1f / 60f);
                yield return null;
            }

            var sb = new StringBuilder("[검증] 눈높이에서 수평으로만 조준해 굴착했을 때 남는 층\n");
            sb.AppendLine($"        발 y={controller.transform.position.y:0.00}, 눈높이 {controller.EyeHeight:0.00}m, " +
                          $"카메라 y={camT.position.y:0.00}");
            for (int step = 1; step <= 3; step++)
            {
                sb.Append($"        {step}칸 앞 x={x + step}: ");
                for (int level = 1; level <= 3; level++)
                {
                    var t = world.GetBlock(x + step, floorY + level, z);
                    sb.Append($" y{floorY + level}(다리/머리 {level})={t}");
                }
                var feet = new Vector3(x + step + 0.5f, floorY + 1f, z + 0.5f);
                sb.AppendLine(CapsuleBlocked(feet, out string names) ? $"  → 캡슐 막힘 ({names})" : "  → 캡슐 통과");
            }

            int legY = floorY + 1;
            int headY = floorY + 2;
            BlockType legBlock = world.GetBlock(x + 1, legY, z);
            BlockType headBlock = world.GetBlock(x + 1, headY, z);
            bool blocked = CapsuleBlocked(new Vector3(x + 1.5f, floorY + 1f, z + 0.5f), out _);

            sb.AppendLine();
            sb.AppendLine($"        ==> 머리층 y{headY} = {headBlock} (파였다), 다리층 y{legY} = {legBlock} (안 파였다)");
            sb.AppendLine($"        ==> 눈높이 {controller.EyeHeight:0.00}m 는 항상 머리층(발+1m~발+2m) 안에 들어간다.");
            sb.AppendLine("        ==> 수평 조준 레이는 머리층만 훑는다. 다리칸을 파려면 아래를 봐야 한다");
            sb.AppendLine($"            (1칸 앞 다리칸 중심을 겨누려면 약 {Mathf.Atan2(controller.EyeHeight - 0.5f, 1f) * Mathf.Rad2Deg:0}도 아래).");

            Debug.Log(sb.ToString());

            Assert.AreEqual(BlockType.Air, headBlock, "수평 조준이면 머리층은 파여야 한다");
            Assert.AreNotEqual(BlockType.Air, legBlock, "재현 전제: 수평 조준만으로는 다리층이 안 파여야 한다");
            Assert.IsTrue(blocked, "재현 전제: 다리층이 남아 있으므로 캡슐이 막혀야 한다");
        }

        // --- 5. F1 진단 덤프가 실제로 동작하는지 ---

        [UnityTest]
        public IEnumerator F1_진단_덤프가_예외_없이_출력된다()
        {
            int x = 20, z = 24, floorDepth = 6;
            PlacePlayerStandingAt(x, z, floorDepth);
            int floorY = WorldSettings.YOfDepth(floorDepth);

            // 재현 상태를 만든다: 머리층만 3칸 파고 다리층은 그대로 둔다.
            for (int step = 1; step <= 3; step++)
                world.SetBlock(x + step, floorY + 2, z, BlockType.Air);
            world.FlushDirtyChunks();
            Physics.SyncTransforms();

            camT.position = controller.transform.position + Vector3.up * controller.EyeHeight;
            camT.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up);
            yield return new WaitForFixedUpdate();

            string report = bootstrap.Diagnostics.BuildReport();
            Debug.Log(report);

            Assert.IsNotNull(bootstrap.Diagnostics, "GameBootstrap 이 PlayerDiagnostics 를 붙이지 않았다");
            StringAssert.Contains("[플레이어]", report);
            StringAssert.Contains("[블록 / 콜라이더 대조]", report);
            StringAssert.Contains("[정면 캡슐 통과 검사]", report);
        }
    }
}
