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
    /// "파냈는데 앞으로 못 간다" 재현 시도 — 굴착 경로·블록 종류·검증 방식을 바꿔 가며 좁힌다.
    ///
    /// B-1(밀도 지형) 이후:
    ///  - 1칸 폭 x 2칸 높이 갱도(CellStage.ClearCell 로 칸 단위로 판 것)는 아직 의미가 있다 — 설치물 테스트가 그 갱도를 쓴다. 다만 Surface Nets 가
    ///    바닥·벽이 만나는 모서리를 깎아서(모따기) 바닥이 가운데가 낮은 얕은 V 자가 된다. 그래서 캡슐을 바닥 평면에 **딱 붙여** 놓는
    ///    정적 겹침 검사는 1cm 쯤 걸린다 — 실제 CharacterController 는 접촉 여유(skinWidth)만큼 뜬 채 지나가므로 발을 skinWidth 만큼 띄워 검사한다.
    ///  - 새 지형에서 사용자가 파는 굴은 곡괭이 구(r=0.8)·드릴 구(r=1.6)가 이어진 둥근 굴이다. 그 굴을 **진짜 PlayerMiner** 로 파고
    ///    **진짜 Tick** 으로 지나가는 테스트가 여기 있다 (구 굴 전반은 TerrainMovementTests 가 맡는다).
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
        MovementRig rig;

        const float CapsuleRadius = 0.35f;
        const float CapsuleHeight = 1.7f;   // FirstPersonController.standHeight 와 맞춘다
        const float Dt = 1f / 60f;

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

            // 입력 디바이스가 없는 배치모드라 컨트롤러/미너의 Update 는 끄고 직접 구동한다 (MovementRig 가 끈다).
            rig = new MovementRig(bootstrap);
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
            CellStage.ClearCell(world, new Vector3Int(x, floorY + 1, z));   // 다리 칸
            CellStage.ClearCell(world, new Vector3Int(x, floorY + 2, z));   // 머리 칸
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

        /// <summary>이 발 위치에서 서 있는 캡슐(키 1.7)이 겹치지 않는 최대 반지름 (0.005m 간격으로 키운다). 통로의 실효 여유를 숫자로 본다.</summary>
        static float MaxFreeRadius(Vector3 feet)
        {
            float best = 0f;
            for (float r = 0.20f; r <= 0.50f; r += 0.005f)
            {
                Vector3 bottom = feet + Vector3.up * r;
                Vector3 top = feet + Vector3.up * Mathf.Max(CapsuleHeight - r, r);
                if (Physics.CheckCapsule(bottom, top, r, ~0, QueryTriggerInteraction.Ignore)) break;
                best = r;
            }
            return best;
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
                foreach (var b in corridor) CellStage.ClearCell(world, b);
                world.FlushDirtyChunks();
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                // 발은 바닥 평면에서 skinWidth 만큼 띄운다 — CharacterController 가 실제로 서는 높이다 (착지 y=0.040 로 실측).
                // 바닥 평면에 딱 붙이면 모따기된 모서리(가운데가 낮은 얕은 V 바닥)에 1cm 쯤 걸려 11칸이 전부 막힌다 (아래 "붙임" 수치).
                int blocked = 0;
                string firstBlocker = "";
                for (int x = 20; x <= 30; x++)
                {
                    var feet = new Vector3(x + 0.5f, floorY + 1f + controller.skinWidth, z + 0.5f);
                    if (CapsuleBlocked(feet, out string names))
                    {
                        blocked++;
                        if (firstBlocker.Length == 0) firstBlocker = $"x={x} → {names}";
                    }
                }

                // 통로 한가운데에서 서 있는 캡슐이 안 걸리는 최대 반지름을 발 높이(바닥 위 띄움)별로 잰다.
                // 바닥이 가운데가 낮은 얕은 V 라면 반지름이 클수록 더 띄워야 한다: 띄움 L 에서 최대 반지름 ≈ L / 0.054 (모따기 면 기울기 1/3 → 1.054),
                // 벽까지 여유(0.5m)에서 막힌다. 아래 수치가 그 모양이면 "모서리 모따기 때문" 이 확인된다.
                var mid = new Vector3(25.5f, floorY + 1f, z + 0.5f);
                float free005 = MaxFreeRadius(mid + Vector3.up * 0.005f);
                float free020 = MaxFreeRadius(mid + Vector3.up * 0.020f);
                float freeResting = MaxFreeRadius(mid + Vector3.up * controller.skinWidth);
                report.AppendLine($"        {label}: 11칸 중 막힌 칸 {blocked}개" +
                                  (blocked > 0 ? $"  첫 막힘 {firstBlocker}" : "") +
                                  $" | 통로 한가운데 캡슐 최대 반지름(캡슐 반지름 {CapsuleRadius:0.000}m): 바닥 위 0.005m 띄움 {free005:0.000} / 0.020m {free020:0.000} / skinWidth({controller.skinWidth:0.00})만큼 띄움 {freeResting:0.000}");
                if (blocked > 0) failures.Add(label);
                if (freeResting < CapsuleRadius) failures.Add(label + $" (자유 반지름 {freeResting:0.000} < {CapsuleRadius:0.00})");

                z += 6;   // 다음 케이스는 다른 줄에서
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, $"2칸 높이로 팠는데 캡슐이 막히는 깊이가 있다: {string.Join(" / ", failures)}");
        }

        // --- 2. PlayerMiner 굴착 경로로 판 굴 (B-1: 구 깎기) ---
        //
        // 옛 테스트는 "정면 2칸 x 위아래 2층 = 4칸을 한 칸씩 조준해서 캔다" 는 칸 단위 굴착을 전제했다. 새 지형에서 PlayerMiner 는
        // 조준한 점을 중심으로 구(곡괭이 r=0.8)를 깎으므로 그 전제가 없다 — 대신 같은 질문("실제 굴착 경로로 판 굴을 지나갈 수 있나")을
        // 진짜 PlayerMiner 로 판 둥근 굴로 던진다. 구 굴 일반(드릴·경사·능선·이음매·천장)은 TerrainMovementTests 가 맡는다.

        /// <summary>
        /// 입구 트렌치 착지면에서 벽을 눈높이로 수평 조준한 채 PlayerMiner 로 판다. 조준점이 사거리 밖으로 물러나(더 깎을 표면이 없다)
        /// 멈출 때까지. 반환: 쓴 프레임 수.
        /// </summary>
        int DigWithMiner(Vector3 standFoot, Vector3 forward, PickaxeTier tier, int maxFrames)
        {
            rig.Teleport(standFoot, Quaternion.LookRotation(forward, Vector3.up).eulerAngles.y);
            rig.Idle(10);
            camT.position = standFoot + Vector3.up * controller.EyeHeight;
            camT.rotation = Quaternion.LookRotation(forward, Vector3.up);
            miner.pickaxe = tier;

            int frames = 0;
            for (; frames < maxFrames; frames++)
            {
                miner.Tick(true, Dt);
                if (!miner.HasTarget) break;
            }
            world.FlushDirtyChunks();
            Physics.SyncTransforms();
            return frames;
        }

        const float LandingY = -5f;
        const float LandingX = 13.5f, LandingZ = 31.5f;

        [UnityTest]
        public IEnumerator PlayerMiner_굴착_경로로_판_굴도_엎드려_끝까지_통과할_수_있다()
        {
            var report = new StringBuilder("[검증] 진짜 PlayerMiner(강철 곡괭이 r=0.8)로 눈높이 수평 굴착 → 엎드려 진짜 Tick 으로 통과\n");
            var failures = new List<string>();

            // (이름, 선 자리, 방향, 재질을 돌로 통일?) — +x 는 자연 지층(흙 → 약한 돌), +z 는 약한 돌로 통일
            var cases = new (string label, Vector3 foot, Vector3 dir, bool weakStone)[]
            {
                ("동쪽 벽(+x) 자연 지층", new Vector3(LandingX, LandingY, LandingZ), Vector3.right, false),
                ("북쪽 벽(+z) 약한 돌", new Vector3(LandingX, LandingY, LandingZ), Vector3.forward, true),
            };

            foreach (var c in cases)
            {
                float eyeY = c.foot.y + controller.EyeHeight;
                if (c.weakStone)
                {
                    // 굴이 뚫릴 부피(서 있는 자리에서 방향으로 10m, 옆으로 3m)를 약한 돌로 통일한다 — 재질이 흙/돌/광석 덩어리로 갈리지 않게
                    Vector3 a = c.foot, b = c.foot + c.dir * 10f;
                    rig.UniformMaterial(new Vector3(Mathf.Min(a.x, b.x) - 3f, -9f, Mathf.Min(a.z, b.z) - 3f),
                                        new Vector3(Mathf.Max(a.x, b.x) + 3f, -1.5f, Mathf.Max(a.z, b.z) + 3f), BlockType.WeakStone);
                }

                int frames = DigWithMiner(c.foot, c.dir, PickaxeTier.Steel, 2400);
                yield return new WaitForFixedUpdate();

                // 굴 한가운데 선(눈높이)을 따라 쏴서 파인 깊이와 굴 바닥 높이를 잰다
                Vector3 mouth = c.foot + c.dir * 1.5f;   // 벽 면 근처
                Vector3 origin = new Vector3(mouth.x, eyeY, mouth.z) + c.dir * 1.0f;
                float depth = Physics.Raycast(origin, c.dir, out var endHit, 12f, ~0, QueryTriggerInteraction.Ignore) ? endHit.distance : 12f;
                float floorY = rig.GroundY(origin.x + c.dir.x * 0.5f, origin.z + c.dir.z * 0.5f, eyeY);
                float endAlong = Vector3.Dot(origin + c.dir * depth - c.foot, c.dir);   // 서 있는 자리에서 굴 끝까지

                // 엎드려서 굴 안으로: 열린 자리에서 엎드린 뒤 굴 바닥으로 옮긴다 (바닥이 발 위 0.76m 라 걸어 올라타지 못한다)
                float yaw = Quaternion.LookRotation(c.dir, Vector3.up).eulerAngles.y;
                rig.Teleport(c.foot, yaw);
                rig.Idle(10, crouch: true);
                Vector3 inside = c.foot + c.dir * (endAlong - Mathf.Min(depth, 3.0f) + 0.2f);
                rig.Teleport(new Vector3(inside.x, floorY + 0.03f, inside.z), yaw);
                rig.Idle(15, crouch: true);
                float goalAlong = endAlong - 0.9f;
                var log = rig.Drive(1500, _ => MoveInput.Forward(crouch: true), l => Vector3.Dot(l.End - c.foot, c.dir) >= goalAlong);
                bool reached = Vector3.Dot(log.End - c.foot, c.dir) >= goalAlong;
                int stuck = log.StuckFrames(c.dir, controller.proneSpeed);

                report.AppendLine($"        {c.label}: 미너 {frames}프레임({frames / 60f:0.0}초)에 굴 깊이 약 {depth:0.0}m (끝까지 서 있는 자리에서 {endAlong:0.0}m), 굴 바닥 y={floorY:0.00} (착지면 {LandingY:0.0} 위 {floorY - LandingY:0.00}m), " +
                                  $"조준 가능 중단 사유 HasTarget={miner.HasTarget}; 엎드려 통과 {(reached ? "성공" : "실패")} (끝 위치 {log.End.x:0.00}, {log.End.z:0.00}), 끼임 {stuck}");

                if (depth < 2.0f) failures.Add($"{c.label}: 미너가 굴을 거의 못 팠다 (깊이 {depth:0.0}m)");
                if (!reached) failures.Add($"{c.label}: 엎드려서 굴 끝까지 못 갔다");
                if (stuck > 0) failures.Add($"{c.label}: 끼임 {stuck}프레임");

                rig.Teleport(new Vector3(LandingX, LandingY + 0.1f, LandingZ), 90f);
                rig.Idle(10);   // 다음 사례 전에 열린 곳으로 돌려 세운다 (엎드림이 풀려 서 있어야 눈높이 조준이 맞다)
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator PlayerMiner_드릴로_눈높이_수평_굴착한_굴은_서서_끝까지_통과할_수_있다()
        {
            // SPEC 20-3: 드릴(r=1.6)은 눈높이(1.56m)에서 수평으로 겨눠도 굴 바닥이 발 근처에 닿아 서서 지나간다는 설계다.
            // 곡괭이 굴(엎드려 통과, 위 테스트)과 짝이 되는 반대편 증명 — 진짜 PlayerMiner(구 중심 고정)로 파고 진짜 Tick 으로 서서 걷는다.
            var report = new StringBuilder("[검증] 진짜 PlayerMiner(드릴 r=1.6)로 눈높이 수평 굴착 → 서서 진짜 Tick 으로 통과\n");
            var failures = new List<string>();

            var cases = new (string label, Vector3 foot, Vector3 dir, bool weakStone)[]
            {
                ("동쪽 벽(+x) 자연 지층", new Vector3(LandingX, LandingY, LandingZ), Vector3.right, false),
                ("북쪽 벽(+z) 약한 돌", new Vector3(LandingX, LandingY, LandingZ), Vector3.forward, true),
            };

            foreach (var c in cases)
            {
                float eyeY = c.foot.y + controller.EyeHeight;
                if (c.weakStone)
                {
                    Vector3 a = c.foot, b = c.foot + c.dir * 10f;
                    rig.UniformMaterial(new Vector3(Mathf.Min(a.x, b.x) - 4f, -10f, Mathf.Min(a.z, b.z) - 4f),
                                        new Vector3(Mathf.Max(a.x, b.x) + 4f, -1f, Mathf.Max(a.z, b.z) + 4f), BlockType.WeakStone);
                }

                int frames = DigWithMiner(c.foot, c.dir, PickaxeTier.Drill, 2400);
                yield return new WaitForFixedUpdate();

                Vector3 mouth = c.foot + c.dir * 1.5f;
                Vector3 origin = new Vector3(mouth.x, eyeY, mouth.z) + c.dir * 1.0f;
                float depth = Physics.Raycast(origin, c.dir, out var endHit, 12f, ~0, QueryTriggerInteraction.Ignore) ? endHit.distance : 12f;
                float floorY = rig.GroundY(origin.x + c.dir.x * 0.5f, origin.z + c.dir.z * 0.5f, eyeY);
                float endAlong = Vector3.Dot(origin + c.dir * depth - c.foot, c.dir);

                // 선 채로 굴 안으로 걸어 들어간다 — 열린 곳(착지면)에서 출발해 굴 끝 0.9m 앞까지.
                float yaw = Quaternion.LookRotation(c.dir, Vector3.up).eulerAngles.y;
                rig.Teleport(c.foot, yaw);
                rig.Idle(10);
                float goalAlong = endAlong - 0.9f;
                var log = rig.Drive(1500, _ => MoveInput.Forward(), l => Vector3.Dot(l.End - c.foot, c.dir) >= goalAlong);
                bool reached = Vector3.Dot(log.End - c.foot, c.dir) >= goalAlong;
                int stuck = log.StuckFrames(c.dir, controller.walkSpeed);

                report.AppendLine($"        {c.label}: 미너 {frames}프레임({frames / 60f:0.0}초)에 굴 깊이 약 {depth:0.0}m, 굴 바닥 y={floorY:0.00} (착지면 {LandingY:0.0} 위 {floorY - LandingY:0.00}m); " +
                                  $"서서 통과 {(reached ? "성공" : "실패")} (끝 위치 {log.End.x:0.00}, {log.End.z:0.00}, 굴 안 진행 {Vector3.Dot(log.End - c.foot, c.dir):0.00}/{goalAlong:0.00}m), 끼임 {stuck}");

                if (depth < 2.0f) failures.Add($"{c.label}: 미너가 굴을 거의 못 팠다 (깊이 {depth:0.0}m)");
                if (!reached) failures.Add($"{c.label}: 서서 굴 끝까지 못 갔다");
                if (stuck > 0) failures.Add($"{c.label}: 끼임 {stuck}프레임");

                rig.Teleport(new Vector3(LandingX, LandingY + 0.1f, LandingZ), 90f);
                rig.Idle(10);
            }

            Debug.Log(report.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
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
                    CellStage.ClearCell(world, new Vector3Int(x + step, floorY + 1, z));
                    CellStage.ClearCell(world, new Vector3Int(x + step, floorY + 2, z));
                }
                world.FlushDirtyChunks();
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                float startX = controller.transform.position.x;

                // 진짜 FirstPersonController.Tick 으로 구동한다 (이동식을 베끼지 않는다 — 배치모드에는 키보드가 없어
                // 컴포넌트의 Update 로는 이동 입력이 안 들어오므로 입력만 대신 준다). 플레이어는 +X(yaw 90)를 보고 있다.
                controller.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                for (int frame = 0; frame < 120; frame++)
                    controller.Tick(Vector2.up, false, false, false, Dt);
                yield return null;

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

        // --- 4. 재현: 눈높이에서 수평으로만 조준하면 굴 바닥이 발 위 0.76m 라 서서는 못 들어간다 ---

        /// <summary>
        /// 사용자 증상("파냈는데 앞으로 못 간다")의 새 지형 버전이다.
        ///
        /// 서서 눈높이(발 위 1.56m)에서 수평으로 조준하면 구(반지름 0.8)의 가장 낮은 점이 발 위 0.76m 다 — 굴 바닥이 발보다 높다.
        /// 걷기 한계(stepOffset ≤ 0.3)를 넘어 걸어서는 못 들어간다. 의도된 결과다: 굴 지름 1.6m < 서기 캡슐 1.78m 라
        /// 한 줄 굴은 어차피 서서는 못 지나가고, 사용자가 원한 것은 "좁은 굴에서 엎드리기가 동작해야 한다" 였다 (엎드려 통과하는 것은
        /// 위 테스트와 TerrainMovementTests 가 본다).
        ///
        /// 지금은 이 동작을 "현재 동작"으로 고정해 둔다. 바닥을 한 줄 더 파는 쪽으로 고치기로 하면 이 테스트를 뒤집어야 한다.
        /// </summary>
        [UnityTest]
        public IEnumerator 재현_눈높이_수평조준만으로_판_굴은_바닥이_발_위_0점76이라_서서는_걸어_못_들어간다()
        {
            var foot = new Vector3(LandingX, LandingY, LandingZ);
            int frames = DigWithMiner(foot, Vector3.right, PickaxeTier.Steel, 2400);
            yield return new WaitForFixedUpdate();

            float eyeY = foot.y + controller.EyeHeight;
            float tubeFloor = rig.GroundY(16.0f, LandingZ, eyeY);
            float lift = tubeFloor - LandingY;

            // 굴의 실제 단면 (x=16.0 에서 바닥 위 0.4m 지점 기준 위·좌·우로 쏜다) — 미너가 판 굴이 온전한 구(지름 1.6)인지 본다
            var probe = new Vector3(16.0f, tubeFloor + 0.4f, LandingZ);
            float roofDist = Physics.Raycast(probe, Vector3.up, out var roofHit, 3f, ~0, QueryTriggerInteraction.Ignore) ? roofHit.distance : float.NaN;
            float leftDist = Physics.Raycast(probe, Vector3.back, out var leftHit, 3f, ~0, QueryTriggerInteraction.Ignore) ? leftHit.distance : float.NaN;
            float rightDist = Physics.Raycast(probe, Vector3.forward, out var rightHit, 3f, ~0, QueryTriggerInteraction.Ignore) ? rightHit.distance : float.NaN;

            // 서서 걸어 들어가 본다 (걷기 / 점프를 계속 누르며)
            rig.Teleport(foot, 90f);
            rig.Idle(10);
            var walk = rig.Drive(300, _ => MoveInput.Forward());
            rig.Teleport(foot, 90f);
            rig.Idle(10);
            var hop = rig.Drive(300, _ => MoveInput.Forward(jump: rig.Cc.isGrounded));

            var sb = new StringBuilder("[검증] 눈높이에서 수평으로만 조준해 판 굴 (진짜 PlayerMiner, 강철 곡괭이 r=0.8)\n");
            float ideal = controller.EyeHeight - miner.CarveRadius;
            sb.AppendLine($"        미너 {frames}프레임, 눈높이 {controller.EyeHeight:0.00}m (y={eyeY:0.00}), 굴 바닥 y={tubeFloor:0.00} → 착지면({LandingY:0.0}) 위 {lift:0.00}m " +
                          $"(온전한 구 r={miner.CarveRadius:0.0} 라면 {ideal:0.00}m)");
            sb.AppendLine($"        굴 단면(x=16.0): 바닥 위 0.4m 에서 천장까지 {roofDist:0.00}m → 굴 높이 {0.4f + roofDist:0.00}m, 좌우 벽까지 {leftDist:0.00} / {rightDist:0.00}m → 굴 폭 {leftDist + rightDist:0.00}m (온전한 구라면 높이·폭 1.60, 구가 메쉬로 줄어든 값은 ChunkColliderTests 의 레이 거리 참고)");
            sb.AppendLine($"        서서 걷기 300프레임: 끝 x={walk.End.x:0.00} (벽 x=15.0), 점프 연타: 끝 x={hop.End.x:0.00}, 최고 y={hop.MaxY():0.00}");
            Debug.Log(sb.ToString());

            // 굴 바닥은 온전한 구의 바닥(0.76)보다 낮아질 수 없다 — 미너는 구를 덜 파므로 같거나 더 높다. 걷기 한계보다는 높아야 이 재현이 성립한다.
            Assert.GreaterOrEqual(lift, ideal - 0.12f, "굴 바닥이 온전한 구의 바닥보다 낮다 (구가 설정보다 크게 파였다)");
            Assert.Greater(lift, controller.maxStepOffset, "재현 전제: 굴 바닥이 걷기 한계(stepOffset)보다 높아야 서서 걸어 들어갈 수 없다");
            Assert.Less(walk.End.x, 15.4f, "굴 바닥이 0.76m 높은데 서서 걸어 들어갔다");
            Assert.Less(hop.End.x, 15.6f, "점프를 눌러도 서서는 1.6m 굴에 못 들어간다 (캡슐이 더 크다)");
        }

        // --- 5. F1 진단 덤프가 실제로 동작하는지 ---

        [UnityTest]
        public IEnumerator F1_진단_덤프가_예외_없이_출력된다()
        {
            int x = 20, z = 24, floorDepth = 6;
            PlacePlayerStandingAt(x, z, floorDepth);
            int floorY = WorldSettings.YOfDepth(floorDepth);

            // 재현 상태를 만든다: 머리층만 3칸 파고 다리층은 그대로 둔다 (칸 단위 쓰기).
            for (int step = 1; step <= 3; step++)
                CellStage.ClearCell(world, new Vector3Int(x + step, floorY + 2, z));
            // 그리고 곡괭이 구 하나를 같은 굴 안쪽에 찍는다 (새 지형 깎기도 덤프에 나오는지)
            rig.Carve(new Vector3(x + 5.5f, floorY + 1.6f, z + 0.5f), 0.8f);
            rig.Commit();

            camT.position = controller.transform.position + Vector3.up * controller.EyeHeight;
            camT.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up);
            yield return new WaitForFixedUpdate();

            string report = bootstrap.Diagnostics.BuildReport();
            Debug.Log(report);

            Assert.IsNotNull(bootstrap.Diagnostics, "GameBootstrap 이 PlayerDiagnostics 를 붙이지 않았다");
            StringAssert.Contains("[플레이어]", report);
            StringAssert.Contains("[밀도 / 콜라이더 대조]", report);
            StringAssert.Contains("[정면 캡슐 통과 검사]", report);
            StringAssert.Contains("[전진 스윕 검사]", report);
            StringAssert.Contains("접지", report);
            // 방금 판 자리 근처의 대조에서 유령 콜라이더가 보고되면 안 된다 (콜라이더 갱신이 빠졌다는 뜻)
            StringAssert.DoesNotContain("[이상]", report, "F1 덤프가 밀도와 어긋나는 유령 콜라이더를 보고했다");
        }
    }
}
