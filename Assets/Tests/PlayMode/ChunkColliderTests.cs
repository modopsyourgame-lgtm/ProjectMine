#if PM_B1_LEGACY // B-1: 블록 지형 전제(세로 2칸 규칙·1m 청크 좌표) 테스트 — 새 지형 테스트로 교체될 때까지 컴파일에서 제외. DEVLOG B-1 항목의 제외 목록 참고
using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// "판 자리에 보이지 않는 콜라이더가 남는다" 버그 재현/회귀 테스트.
    ///
    /// 메쉬가 비었는지가 아니라 실제 물리 질의(Physics.OverlapBox)로 확인한다.
    /// 메쉬는 갱신됐는데 콜라이더만 안 갱신되는 게 이 버그의 본질이라, 메쉬를 보면 잡히지 않는다.
    ///
    /// 검사 지점은 청크 내부와 경계(x/y/z 각각)를 모두 덮는다.
    /// 청크는 16^3 이므로 경계는 x,z = 16/32/48, y = -16/-32 근처다.
    /// </summary>
    public class ChunkColliderTests
    {
        GameObject host;
        VoxelWorld world;

        /// <summary>
        /// 블록 한 칸(1m^3) 안쪽만 훑도록 살짝 작게. 이웃 블록 표면에 닿지 않는다.
        ///
        /// 한계: 콜라이더 삼각형은 정확히 칸 경계(오프셋 0.0 / 1.0)에 있으므로
        /// 이 박스(0.1~0.9)는 경계에 딱 붙은 벽을 못 본다.
        /// "칸 안쪽에 콜라이더가 떠 있는가" 만 잡을 수 있다.
        /// 실제로 걸어서 지나갈 수 있는지는 아래 스윕 테스트로 확인한다.
        /// </summary>
        static readonly Vector3 ProbeHalfExtents = new Vector3(0.4f, 0.4f, 0.4f);

        [UnitySetUp]
        public IEnumerator Setup()
        {
            host = new GameObject("ColliderWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (host != null) Object.Destroy(host);
            yield return null;
        }

        static bool IsBlocked(Vector3Int block)
        {
            Vector3 center = new Vector3(block.x + 0.5f, block.y + 0.5f, block.z + 0.5f);
            return Physics.CheckBox(center, ProbeHalfExtents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        }

        static string Describe(Vector3Int b)
        {
            var c = VoxelWorld.ToChunkCoord(b.x, b.y, b.z);
            return $"{b} (깊이 {WorldSettings.DepthOf(b.y)}, 청크 {c}, 로컬 " +
                   $"{WorldSettings.Mod(b.x, 16)},{WorldSettings.Mod(b.y, 16)},{WorldSettings.Mod(b.z, 16)})";
        }

        IEnumerator DigAndSettle(IEnumerable<Vector3Int> blocks)
        {
            foreach (var b in blocks) world.SetBlock(b, BlockType.Air);
            world.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
        }

        void AssertAllClear(IEnumerable<Vector3Int> blocks, string label)
        {
            var stuck = new List<Vector3Int>();
            int total = 0;
            foreach (var b in blocks)
            {
                total++;
                if (IsBlocked(b)) stuck.Add(b);
            }

            var sb = new StringBuilder($"[검증] {label}: {total}칸 중 통과 가능 {total - stuck.Count}칸");
            if (stuck.Count > 0)
            {
                sb.Append($", 막힌 칸 {stuck.Count}개");
                foreach (var b in stuck) sb.Append($"\n        막힘 → {Describe(b)}");
            }
            Debug.Log(sb.ToString());

            Assert.IsEmpty(stuck, $"{label}: 판 자리에 콜라이더가 남아 있다 ({stuck.Count}칸)");
        }

        [UnityTest]
        public IEnumerator 청크_내부에서_판_블록은_통과할_수_있다()
        {
            // 어느 경계에도 걸치지 않는 청크 한복판
            var blocks = new List<Vector3Int>
            {
                new Vector3Int(20, -5, 20),
                new Vector3Int(24, -8, 40),
                new Vector3Int(40, -20, 24),
                new Vector3Int(8, -36, 8),
            };

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "청크 내부 단일 블록");
        }

        [UnityTest]
        public IEnumerator 청크_경계에서_판_블록은_통과할_수_있다()
        {
            // 청크 경계에 딱 붙은 로컬 좌표 0 / 15 지점들
            var blocks = new List<Vector3Int>
            {
                new Vector3Int(32, -5, 20),   // x 로컬 0
                new Vector3Int(31, -5, 21),   // x 로컬 15
                new Vector3Int(20, -5, 32),   // z 로컬 0
                new Vector3Int(21, -5, 31),   // z 로컬 15
                new Vector3Int(20, -16, 20),  // y 로컬 0 (청크 -1 의 바닥)
                new Vector3Int(21, -17, 21),  // y 로컬 15 (청크 -2 의 천장)
                new Vector3Int(22, -32, 22),  // y 로컬 0 (청크 -2 의 바닥)
                new Vector3Int(23, -33, 23),  // y 로컬 15 (청크 -3 의 천장)
                new Vector3Int(48, -32, 48),  // x/y/z 경계가 한 점에서 만남
            };

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "청크 경계 단일 블록");
        }

        [UnityTest]
        public IEnumerator 수직_갱도는_청크_경계를_넘어도_전부_통과할_수_있다()
        {
            // 실제 플레이 동선: 지표면에서 깊이 36까지 내리판다. y = -16, -32 경계를 지난다.
            var blocks = new List<Vector3Int>();
            for (int d = 0; d <= 36; d++)
                blocks.Add(new Vector3Int(20, WorldSettings.YOfDepth(d), 20));

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "수직 갱도 깊이 0~36");
        }

        [UnityTest]
        public IEnumerator 수평_갱도는_청크_경계를_넘어도_전부_통과할_수_있다()
        {
            // x 경계 32 와 z 경계 32 를 각각 가로지르는 두 갱도
            var blocks = new List<Vector3Int>();
            for (int x = 26; x <= 38; x++) blocks.Add(new Vector3Int(x, -10, 20));
            for (int z = 26; z <= 38; z++) blocks.Add(new Vector3Int(20, -10, z));

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "수평 갱도 (x 경계 32 / z 경계 32 통과)");
        }

        [UnityTest]
        public IEnumerator 완전히_묻혀_있던_깊은_청크를_파도_콜라이더가_갱신된다()
        {
            // 생성 직후 "자기도 꽉 찼고 6방향 이웃도 꽉 찬" 청크는 메쉬 스캔을 건너뛴다.
            // 그런 청크를 나중에 파고들어갔을 때 콜라이더가 제대로 생기는지가 이 테스트의 핵심이다.
            var deep = VoxelWorld.ToChunkCoord(20, -20, 20);
            Assert.IsTrue(world.GetChunk(deep).IsFull, "전제: 이 청크는 생성 직후 꽉 차 있어야 한다");

            var blocks = new List<Vector3Int>();
            for (int x = 26; x <= 38; x++) blocks.Add(new Vector3Int(x, -20, 20));   // x 경계 32 통과
            for (int y = -26; y <= -18; y++) blocks.Add(new Vector3Int(20, y, 20));  // 청크 내부 수직
            for (int z = 26; z <= 38; z++) blocks.Add(new Vector3Int(20, -20, z));   // z 경계 32 통과

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "묻혀 있던 깊은 청크 굴착 (깊이 17~25)");
        }

        [UnityTest]
        public IEnumerator 플레이어_키만큼_판_통로는_캡슐이_지나갈_수_있다()
        {
            // 신고된 증상 그대로: "파냈는데 지나갈 수 없다".
            // 블록 한 칸(1m)만 파면 키 1.8m 캡슐은 못 지나간다. 두 칸(2m)을 파야 지나간다.
            const float radius = 0.35f;
            const float height = 1.7f;   // FirstPersonController.standHeight 와 맞춘다

            var oneHigh = new List<Vector3Int>();
            var twoHigh = new List<Vector3Int>();
            for (int x = 26; x <= 38; x++)
            {
                oneHigh.Add(new Vector3Int(x, -6, 44));               // 1칸 높이 통로
                twoHigh.Add(new Vector3Int(x, -6, 20));               // 2칸 높이 통로
                twoHigh.Add(new Vector3Int(x, -5, 20));
            }

            var all = new List<Vector3Int>(oneHigh);
            all.AddRange(twoHigh);
            yield return DigAndSettle(all);

            int oneBlocked = CountCapsuleBlocked(oneHigh, radius, height);
            int twoBlocked = CountCapsuleBlocked(twoHigh, radius, height, onlyFloorLevel: -6);

            Debug.Log($"[검증] 1칸 높이 통로: 캡슐(키 {height}m) 막힌 지점 {oneBlocked}/{oneHigh.Count} " +
                      "(전부 막히는 게 정상 — 블록은 1m, 캡슐은 1.8m)");
            Debug.Log($"[검증] 2칸 높이 통로: 캡슐 막힌 지점 {twoBlocked}/13 (0 이어야 정상)");

            Assert.AreEqual(0, twoBlocked, "2칸 높이로 팠는데도 플레이어 캡슐이 지나갈 수 없다");
            Assert.Greater(oneBlocked, 0, "1칸 높이 통로가 캡슐에 안 걸린다면 캡슐 크기 전제가 틀린 것이다");
        }

        static int CountCapsuleBlocked(IEnumerable<Vector3Int> blocks, float radius, float height, int onlyFloorLevel = int.MinValue)
        {
            int blocked = 0;
            foreach (var b in blocks)
            {
                if (onlyFloorLevel != int.MinValue && b.y != onlyFloorLevel) continue;

                // 발이 블록 바닥에 놓인 상태의 캡슐
                Vector3 feet = new Vector3(b.x + 0.5f, b.y, b.z + 0.5f);
                Vector3 bottom = feet + Vector3.up * radius;
                Vector3 top = feet + Vector3.up * (height - radius);
                if (Physics.CheckCapsule(bottom, top, radius * 0.95f, ~0, QueryTriggerInteraction.Ignore))
                    blocked++;
            }
            return blocked;
        }

        [UnityTest]
        public IEnumerator 판_통로를_캡슐로_쓸어서_지나갈_수_있다()
        {
            // 박스 프로브는 칸 경계에 붙은 벽을 못 본다. 스윕은 본다.
            // 유령 콜라이더가 남아 있다면 이 테스트가 잡아야 한다.
            const float radius = 0.35f;
            const float height = 1.8f;

            var cases = new (int floorY, int z, string label)[]
            {
                (WorldSettings.YOfDepth(3), 20, "깊이 3 바닥 (Dirt)"),
                (WorldSettings.YOfDepth(6), 26, "깊이 6 바닥 (WeakStone)"),
                (WorldSettings.YOfDepth(17), 32, "깊이 17 바닥 (HardStone, 묻혀 있던 청크)"),
            };

            var blocks = new List<Vector3Int>();
            foreach (var (floorY, z, _) in cases)
                for (int x = 26; x <= 38; x++)   // x 경계 32 를 가로지른다
                {
                    blocks.Add(new Vector3Int(x, floorY + 1, z));
                    blocks.Add(new Vector3Int(x, floorY + 2, z));
                }

            yield return DigAndSettle(blocks);

            var sb = new StringBuilder("[검증] 판 통로를 캡슐로 쓸어서 통과 검사 (경계에 붙은 벽까지 잡는다)" + System.Environment.NewLine);
            var failures = new List<string>();

            foreach (var (floorY, z, label) in cases)
            {
                Vector3 feet = new Vector3(26.5f, floorY + 1f, z + 0.5f);
                Vector3 bottom = feet + Vector3.up * (radius + 0.02f);
                Vector3 top = feet + Vector3.up * (height - radius - 0.02f);
                const float distance = 11f;   // x 26 → 37

                if (Physics.CapsuleCast(bottom, top, radius * 0.98f, Vector3.right, out var hit,
                                        distance, ~0, QueryTriggerInteraction.Ignore))
                {
                    sb.AppendLine($"        {label}: {hit.distance:0.00}m 에서 막힘 → {hit.collider.gameObject.name} " +
                                  $"(지점 {hit.point})");
                    failures.Add($"{label} @{hit.distance:0.00}m");
                }
                else
                {
                    sb.AppendLine($"        {label}: {distance:0}m 스윕 통과 (막힘 없음)");
                }
            }

            Debug.Log(sb.ToString());
            Assert.IsEmpty(failures, $"판 통로를 캡슐이 쓸고 지나가지 못한다: {string.Join(" / ", failures)}");
        }

        [UnityTest]
        public IEnumerator 플레이어가_들어갈_크기의_방은_전부_통과할_수_있다()
        {
            // 8개 청크가 만나는 꼭짓점을 중심으로 3x3x3 방을 판다.
            var blocks = new List<Vector3Int>();
            for (int y = -17; y <= -15; y++)
            for (int z = 31; z <= 33; z++)
            for (int x = 31; x <= 33; x++)
                blocks.Add(new Vector3Int(x, y, z));

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "청크 8개 꼭짓점 3x3x3 방");
        }
    }
}
#endif
