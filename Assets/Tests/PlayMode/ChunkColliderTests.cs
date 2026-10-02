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
    /// "판 자리에 보이지 않는 콜라이더가 남는다" 버그 재현/회귀 테스트 — B-1 새 지형(밀도 지형) 판.
    ///
    /// 메쉬가 비었는지가 아니라 실제 물리 질의(Physics.Raycast / CheckSphere)로 확인한다.
    /// 메쉬는 갱신됐는데 콜라이더만 안 갱신되는 게 이 버그의 본질이라, 메쉬를 보면 잡히지 않는다.
    ///
    /// **새 지형에서 콜라이더는 표면(밀도 0.5 를 지나는 면)의 삼각형뿐이다 — 고체 속은 비어 있다.** 그래서 "판 자리가 비었나"는
    /// 속이 빈 점에 CheckSphere 를 대는 것으로는 못 잡는다. 대신 판 구의 **중심에서 사방으로 레이를 쏴서** 첫 표면까지 거리가
    /// 반지름과 맞는지 본다 — 옛 표면(유령 콜라이더)이 구 안에 남아 있으면 레이가 반지름보다 훨씬 일찍 맞고, 새 표면이
    /// 안 만들어졌으면 중심이 고체 속이라 레이가 엉뚱한 곳에서 맞거나 안 맞는다.
    ///
    /// 청크는 8m(표본 16^3) 이다. 청크 경계는 8m 배수(x/z = 8·n, y = -8·n)이고 옛 16/32/48 경계는 그 부분집합이다.
    /// 청크 인덱스 y 는 아래가 0 이다(월드 y 와 부호가 반대).
    ///
    /// 뒤쪽 "레거시 칸" 테스트는 1m 칸 호환 층(SetBlock)이 만든 구멍·갱도에 같은 질문을 던진다 — 설치물 테스트의 무대가 그 층이다.
    /// </summary>
    public class ChunkColliderTests
    {
        GameObject host;
        VoxelWorld world;
        readonly TerrainCarver carver = new TerrainCarver();
        readonly CarveResult carved = new CarveResult();

        const float PickaxeRadius = 0.8f;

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

        // ── 새 지형 도우미 ──

        /// <summary>중심 주위 상자(반경 half)의 표본 재질을 약한 돌로 통일한다 — 광맥·암반층·광석 덩어리가 구를 일그러뜨리지 않게.</summary>
        void FillStone(Vector3 center, float half) => FillStoneBox(center - Vector3.one * half, center + Vector3.one * half);

        void FillStoneBox(Vector3 min, Vector3 max)
        {
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
                world.Field.Material[DensityField.Index(i, j, k)] = (byte)BlockType.WeakStone;
        }

        /// <summary>구를 끝까지(구면까지) 깎는다 — 드릴 티어에 아주 큰 작업량.</summary>
        void Carve(Vector3 center, float radius)
        {
            carver.Carve(world, center, radius, 1e6f, PickaxeTier.Drill, null, null, carved);
        }

        IEnumerator Settle()
        {
            world.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
        }

        static readonly Vector3[] Directions = BuildDirections();

        static Vector3[] BuildDirections()
        {
            var list = new List<Vector3>();
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
                if (x != 0 || y != 0 || z != 0) list.Add(new Vector3(x, y, z).normalized);
            return list.ToArray();
        }

        struct RadialReport { public float Min, Max; public int Misses; public int Bad; }

        /// <summary>center 에서 사방 26방향으로 레이를 쏴 첫 표면 거리를 잰다. expected ± tolerance 밖(또는 안 맞음)이면 Bad.</summary>
        static RadialReport Radial(Vector3 center, float expected, float tolerance, Vector3[] dirs = null)
        {
            var r = new RadialReport { Min = float.PositiveInfinity, Max = 0f };
            foreach (var d in dirs ?? Directions)
            {
                if (!Physics.Raycast(center, d, out var hit, expected + 3f, ~0, QueryTriggerInteraction.Ignore))
                {
                    r.Misses++;
                    r.Bad++;
                    continue;
                }
                r.Min = Mathf.Min(r.Min, hit.distance);
                r.Max = Mathf.Max(r.Max, hit.distance);
                if (Mathf.Abs(hit.distance - expected) > tolerance) r.Bad++;
            }
            return r;
        }

        static string Where(Vector3 p)
        {
            var c = VoxelWorld.ChunkCoordOfPoint(p);
            return $"{p} (깊이 {WorldSettings.DepthOf(Mathf.FloorToInt(p.y))}, 청크 {c})";
        }

        void AssertSphereHole(Vector3 center, float radius, string label, StringBuilder sb)
        {
            var r = Radial(center, radius, 0.28f);
            bool free = !Physics.CheckSphere(center, radius - 0.25f, ~0, QueryTriggerInteraction.Ignore);
            sb.AppendLine($"        {label} {Where(center)}: 사방 레이 표면 거리 {r.Min:0.00}~{r.Max:0.00}m (기대 {radius:0.00}±0.28), 어긋남 {r.Bad}/{Directions.Length} (안 맞음 {r.Misses}), 속 빈 구(r={radius - 0.25f:0.00}) {(free ? "비어 있음" : "콜라이더 걸림")}");
            Assert.AreEqual(0, r.Bad, $"{label} {Where(center)}: 판 구멍의 콜라이더가 구면과 어긋난다 (표면 거리 {r.Min:0.00}~{r.Max:0.00}, 기대 {radius:0.00}) — 유령 콜라이더이거나 새 표면이 안 만들어졌다");
            Assert.IsTrue(free, $"{label} {Where(center)}: 판 구멍 안(반지름 {radius - 0.25f:0.00})에 콜라이더가 남아 있다");
        }

        // ── 새 지형 테스트 ──

        [UnityTest]
        public IEnumerator 청크_내부에서_구로_판_자리는_콜라이더가_정확히_구면이다()
        {
            // 어느 경계에도 걸치지 않는 청크 한복판들 (청크 8m: 경계는 8 의 배수)
            var centers = new[]
            {
                new Vector3(20f, -5f, 20f),     // 청크 x16~24, y-8~0, z16~24
                new Vector3(28f, -12f, 44f),
                new Vector3(44f, -20f, 28f),
                new Vector3(12f, -36f, 12f),
            };
            var sb = new StringBuilder("[검증] 청크 내부에서 구(r=0.8)로 판 자리의 콜라이더\n");
            foreach (var c in centers) { FillStone(c, 2.5f); Carve(c, PickaxeRadius); }
            var drill = new Vector3(52f, -14f, 12f);   // 드릴 구(r=1.6) 하나 — 메쉬가 구를 얼마나 줄이는지 반지름에 따라 본다
            FillStone(drill, 4f);
            Carve(drill, 1.6f);
            yield return Settle();
            foreach (var c in centers) AssertSphereHole(c, PickaxeRadius, "청크 내부", sb);
            AssertSphereHole(drill, 1.6f, "청크 내부(드릴 r=1.6)", sb);
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 청크_경계에_걸친_구는_이웃_청크들과_이음매_없이_이어진다()
        {
            // 구의 중심이 경계 평면 위에 있다 — 구가 두 청크(또는 네 개, 여덟 개)에 정확히 반씩 걸친다.
            var centers = new[]
            {
                new Vector3(32f, -5f, 20f),       // x 경계 32
                new Vector3(24f, -5f, 20f),       // x 경계 24 (옛 16 단위 청크에선 경계가 아니던 곳)
                new Vector3(20f, -8f, 20f),       // y 경계 -8
                new Vector3(20f, -5f, 32f),       // z 경계 32
                new Vector3(20f, -5f, 40f),       // z 경계 40
                new Vector3(40f, -16f, 40f),      // x/y/z 세 경계가 한 점에서 만난다 — 청크 8개
                new Vector3(48f, -32f, 48f),
                new Vector3(8f, -24f, 56f),
            };
            var sb = new StringBuilder("[검증] 청크 경계 위에 중심을 둔 구(r=0.8)의 콜라이더\n");
            foreach (var c in centers) { FillStone(c, 2.5f); Carve(c, PickaxeRadius); }
            yield return Settle();
            foreach (var c in centers) AssertSphereHole(c, PickaxeRadius, "경계 위 구", sb);
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 수직_갱도는_청크_y경계를_넘어도_전부_구면이고_바닥까지_이어진다()
        {
            // 지표면에서 깊이 37까지 구를 이어 내리판다. y = -8, -16, -24, -32 청크 경계를 지난다.
            const float x = 20f, z = 20f, bottomCenterY = -37f;
            FillStoneBox(new Vector3(x - 3f, -42f, z - 3f), new Vector3(x + 3f, 0.3f, z + 3f));   // 암반층·광맥·광석이 구를 일그러뜨리지 않게
            float lastY = 0.4f;
            for (float y = 0.4f; y >= bottomCenterY; y -= 0.4f) { Carve(new Vector3(x, y, z), PickaxeRadius); lastY = y; }
            yield return Settle();

            var sb = new StringBuilder("[검증] 수직 갱도(깊이 0~37) — 청크 y 경계를 지나며 속이 비어 있고 구면인가\n");
            int bad = 0, checkedLevels = 0;
            for (float y = -2f; y >= bottomCenterY + 1f; y -= 1.0f)
            {
                // 수평 8방향 (축 4 + 대각 4) 만 쏜다 — 갱도 벽
                var dirs = new[]
                {
                    Vector3.right, Vector3.left, Vector3.forward, Vector3.back,
                    new Vector3(1, 0, 1).normalized, new Vector3(1, 0, -1).normalized, new Vector3(-1, 0, 1).normalized, new Vector3(-1, 0, -1).normalized,
                };
                var r = Radial(new Vector3(x, y, z), PickaxeRadius, 0.28f, dirs);
                checkedLevels++;
                if (r.Bad > 0) { bad++; sb.AppendLine($"        y={y:0.0}: 벽 거리 {r.Min:0.00}~{r.Max:0.00} (어긋남 {r.Bad}/8, 안 맞음 {r.Misses})"); }
            }

            // 갱도 한가운데로 위에서 아래로 쏜다: 지표 구멍을 지나 갱도 바닥(구 바닥 = 마지막 구 중심 - 0.8)에 맞아야 한다
            bool hit = Physics.Raycast(new Vector3(x, 2f, z), Vector3.down, out var floorHit, 60f, ~0, QueryTriggerInteraction.Ignore);
            float expectedFloor = lastY - PickaxeRadius;
            sb.AppendLine($"        {checkedLevels}개 높이 중 벽이 어긋난 높이 {bad}개; 위에서 쏜 레이 바닥 y={(hit ? floorHit.point.y.ToString("0.00") : "안 맞음")} (기대 {expectedFloor:0.00}±0.3)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(0, bad, "수직 갱도 벽 콜라이더가 구면과 어긋나는 높이가 있다 (청크 y 경계에서 갱신이 빠졌을 수 있다)");
            Assert.IsTrue(hit, "갱도 한가운데로 쏜 레이가 아무것도 못 맞혔다 (바닥 콜라이더 없음)");
            Assert.AreEqual(expectedFloor, floorHit.point.y, 0.3f, "갱도 바닥이 마지막 구 바닥과 다르다 — 중간에 유령 콜라이더가 가로막고 있다");
        }

        [UnityTest]
        public IEnumerator 수평_갱도는_청크_x경계_z경계를_넘어도_구면이고_구가_막힘없이_쓸려간다()
        {
            var sb = new StringBuilder("[검증] 수평 갱도 (x 경계 32 / z 경계 32 통과)\n");
            const float y = -10f;

            // x 방향: z=20 줄, x 24→40
            FillStone(new Vector3(32f, y, 20f), 10f);
            for (float x = 24f; x <= 40f; x += 0.4f) Carve(new Vector3(x, y, 20f), PickaxeRadius);
            // z 방향: x=44 줄, z 24→40 (겹치지 않게 x 를 띄운다)
            FillStone(new Vector3(44f, y, 32f), 10f);
            for (float z = 24f; z <= 40f; z += 0.4f) Carve(new Vector3(44f, y, z), PickaxeRadius);
            yield return Settle();

            int bad = 0;
            for (float x = 25f; x <= 39f; x += 1.0f)
            {
                var r = Radial(new Vector3(x, y, 20f), PickaxeRadius, 0.28f, new[] { Vector3.up, Vector3.down, Vector3.forward, Vector3.back });
                if (r.Bad > 0) { bad++; sb.AppendLine($"        x 갱도 x={x:0.0}: 벽 거리 {r.Min:0.00}~{r.Max:0.00}"); }
            }
            for (float z = 25f; z <= 39f; z += 1.0f)
            {
                var r = Radial(new Vector3(44f, y, z), PickaxeRadius, 0.28f, new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right });
                if (r.Bad > 0) { bad++; sb.AppendLine($"        z 갱도 z={z:0.0}: 벽 거리 {r.Min:0.00}~{r.Max:0.00}"); }
            }

            // 반지름 0.35 구를 갱도 축을 따라 쓸어 본다 — 이음매에 턱이나 유령 면이 있으면 막힌다
            bool xBlocked = Physics.SphereCast(new Vector3(25f, y, 20f), 0.35f, Vector3.right, out var xHit, 13f, ~0, QueryTriggerInteraction.Ignore);
            bool zBlocked = Physics.SphereCast(new Vector3(44f, y, 25f), 0.35f, Vector3.forward, out var zHit, 13f, ~0, QueryTriggerInteraction.Ignore);
            sb.AppendLine($"        벽이 어긋난 지점 {bad}개; 반지름 0.35 구 쓸기: x 갱도 13m {(xBlocked ? $"{xHit.distance:0.00}m 에서 막힘" : "막힘 없음")}, z 갱도 13m {(zBlocked ? $"{zHit.distance:0.00}m 에서 막힘" : "막힘 없음")}");
            Debug.Log(sb.ToString());

            Assert.AreEqual(0, bad, "수평 갱도 벽 콜라이더가 구면과 어긋나는 지점이 있다");
            Assert.IsFalse(xBlocked, "x 갱도를 구로 쓸었더니 청크 이음매에서 막힌다");
            Assert.IsFalse(zBlocked, "z 갱도를 구로 쓸었더니 청크 이음매에서 막힌다");
        }

        [UnityTest]
        public IEnumerator 완전히_묻혀_있던_깊은_청크를_파면_그때_표면과_콜라이더가_생긴다()
        {
            // 생성 직후 표면이 없는(= GameObject 도 콜라이더도 없는) 깊은 청크를 처음 파고들어갈 때 콜라이더가 제대로 생기는지가 핵심이다.
            var deepPoint = new Vector3(20f, -20f, 20f);
            var coord = VoxelWorld.ChunkCoordOfPoint(deepPoint);
            var chunk = world.GetChunk(coord);
            Assert.IsNotNull(chunk, "청크를 찾지 못했다");
            Assert.IsFalse(chunk.HasSurface, $"전제: 청크 {coord} 는 생성 직후 표면이 없어야 한다 (통째로 고체)");
            Assert.IsNull(chunk.GameObject, "전제: 표면 없는 청크에는 GameObject 가 없어야 한다");

            // 그 청크 안에서 x 경계(32) 방향으로, 청크 내부 수직으로 판다
            var centers = new List<Vector3>();
            for (float x = 18f; x <= 23f; x += 0.4f) centers.Add(new Vector3(x, -20f, 20f));
            for (float y = -22f; y <= -18f; y += 0.4f) centers.Add(new Vector3(21f, y, 21f));
            FillStone(new Vector3(20f, -21f, 21f), 6f);
            foreach (var c in centers) Carve(c, PickaxeRadius);
            var isolated = new Vector3(17.5f, -22.5f, 22.5f);   // 같은 청크 안, 위 굴과 떨어진 구 하나 — 구면 검사용
            Carve(isolated, PickaxeRadius);
            yield return Settle();

            Assert.IsTrue(chunk.HasSurface, "깊은 청크를 팠는데 표면이 안 생겼다");
            Assert.IsNotNull(chunk.GameObject, "깊은 청크를 팠는데 GameObject 가 안 생겼다");
            Assert.IsNotNull(chunk.Collider.sharedMesh, "깊은 청크를 팠는데 콜라이더 메쉬가 비어 있다");

            var sb = new StringBuilder($"[검증] 묻혀 있던 깊은 청크 {coord} 굴착 후: 삼각형 {chunk.TriangleCount}개, 정점 {chunk.VertexCount}개\n");
            AssertSphereHole(isolated, PickaxeRadius, "깊은 청크", sb);
            Debug.Log(sb.ToString());
        }

        // ═══ 레거시 칸 호환 층 (SetBlock) — 설치물 테스트의 무대 ═══
        //
        // 1m 칸 하나 = 표본 2x2x2 를 비운다. 칸의 모서리·꼭짓점은 Surface Nets 가 깎아(모따기) 구석이 안으로 0.17m 쯤 들어오므로
        // 칸 안쪽을 훑는 프로브는 구석을 피한다(반폭 0.3 → 구석 점 합 0.6 > 모따기 면 0.5).

        static readonly Vector3 ProbeHalfExtents = new Vector3(0.3f, 0.3f, 0.3f);

        static bool IsBlocked(Vector3Int block)
        {
            Vector3 center = new Vector3(block.x + 0.5f, block.y + 0.5f, block.z + 0.5f);
            return Physics.CheckBox(center, ProbeHalfExtents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        }

        static string Describe(Vector3Int b)
        {
            var center = new Vector3(b.x + 0.5f, b.y + 0.5f, b.z + 0.5f);
            var c = VoxelWorld.ChunkCoordOfPoint(center);
            return $"{b} (깊이 {WorldSettings.DepthOf(b.y)}, 청크 {c}, 청크 안 로컬 " +
                   $"{WorldSettings.Mod(b.x, 8)},{WorldSettings.Mod(b.y, 8)},{WorldSettings.Mod(b.z, 8)})";
        }

        IEnumerator DigAndSettle(IEnumerable<Vector3Int> blocks)
        {
            foreach (var b in blocks) world.SetBlock(b, BlockType.Air);
            yield return Settle();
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
        public IEnumerator 레거시_칸_청크_내부에서_판_칸은_통과할_수_있다()
        {
            var blocks = new List<Vector3Int>
            {
                new Vector3Int(20, -5, 20),
                new Vector3Int(28, -8, 44),
                new Vector3Int(44, -20, 28),
                new Vector3Int(12, -36, 12),
            };

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "청크 내부 단일 칸");
        }

        [UnityTest]
        public IEnumerator 레거시_칸_청크_경계에서_판_칸은_통과할_수_있다()
        {
            // 청크 경계(8m 배수)에 딱 붙은 로컬 좌표 0 / 7 지점들
            var blocks = new List<Vector3Int>
            {
                new Vector3Int(32, -5, 20),   // x 로컬 0
                new Vector3Int(31, -5, 21),   // x 로컬 7
                new Vector3Int(24, -5, 20),   // x 로컬 0 (옛 16 단위 청크에선 경계가 아니었다)
                new Vector3Int(20, -5, 32),   // z 로컬 0
                new Vector3Int(21, -5, 31),   // z 로컬 7
                new Vector3Int(20, -16, 20),  // y 로컬 0
                new Vector3Int(21, -17, 21),  // y 로컬 7
                new Vector3Int(22, -32, 22),
                new Vector3Int(23, -33, 23),
                new Vector3Int(48, -32, 48),  // x/y/z 경계가 한 점에서 만남
            };

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "청크 경계 단일 칸");
        }

        [UnityTest]
        public IEnumerator 레거시_칸_수직_갱도는_청크_경계를_넘어도_전부_통과할_수_있다()
        {
            // 지표면에서 깊이 36까지 내리판다. y = -8, -16, -24, -32 경계를 지난다.
            var blocks = new List<Vector3Int>();
            for (int d = 0; d <= 36; d++)
                blocks.Add(new Vector3Int(20, WorldSettings.YOfDepth(d), 20));

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "수직 갱도 깊이 0~36");
        }

        [UnityTest]
        public IEnumerator 레거시_칸_수평_갱도는_청크_경계를_넘어도_전부_통과할_수_있다()
        {
            // x 경계 32 와 z 경계 32 를 각각 가로지르는 두 갱도
            var blocks = new List<Vector3Int>();
            for (int x = 26; x <= 38; x++) blocks.Add(new Vector3Int(x, -10, 20));
            for (int z = 26; z <= 38; z++) blocks.Add(new Vector3Int(20, -10, z));

            yield return DigAndSettle(blocks);
            AssertAllClear(blocks, "수평 갱도 (x 경계 32 / z 경계 32 통과)");
        }

        [UnityTest]
        public IEnumerator 레거시_칸_플레이어_키만큼_판_통로는_캡슐이_지나갈_수_있다()
        {
            // 신고된 증상 그대로: "파냈는데 지나갈 수 없다".
            // 블록 한 칸(1m)만 파면 키 1.7m 캡슐은 못 지나간다. 두 칸(2m)을 파야 지나간다.
            const float radius = 0.35f;
            const float height = 1.7f;   // FirstPersonController.standHeight 와 맞춘다
            const float skin = 0.04f;    // CharacterController 가 바닥 위에 실제로 서는 높이 (착지 y=0.040 으로 실측)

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

            int oneBlocked = CountCapsuleBlocked(oneHigh, radius, height, skin);
            int twoBlocked = CountCapsuleBlocked(twoHigh, radius, height, skin, onlyFloorLevel: -6);

            Debug.Log($"[검증] 1칸 높이 통로: 캡슐(키 {height}m) 막힌 지점 {oneBlocked}/{oneHigh.Count} " +
                      "(전부 막히는 게 정상 — 칸은 1m, 캡슐은 1.7m)");
            Debug.Log($"[검증] 2칸 높이 통로: 캡슐 막힌 지점 {twoBlocked}/13 (0 이어야 정상)");

            Assert.AreEqual(0, twoBlocked, "2칸 높이로 팠는데도 플레이어 캡슐이 지나갈 수 없다");
            Assert.Greater(oneBlocked, 0, "1칸 높이 통로가 캡슐에 안 걸린다면 캡슐 크기 전제가 틀린 것이다");
        }

        static int CountCapsuleBlocked(IEnumerable<Vector3Int> blocks, float radius, float height, float skin, int onlyFloorLevel = int.MinValue)
        {
            int blocked = 0;
            foreach (var b in blocks)
            {
                if (onlyFloorLevel != int.MinValue && b.y != onlyFloorLevel) continue;

                // 발이 칸 바닥 위 skin 에 놓인 상태의 캡슐
                Vector3 feet = new Vector3(b.x + 0.5f, b.y + skin, b.z + 0.5f);
                Vector3 bottom = feet + Vector3.up * radius;
                Vector3 top = feet + Vector3.up * (height - radius);
                if (Physics.CheckCapsule(bottom, top, radius * 0.95f, ~0, QueryTriggerInteraction.Ignore))
                    blocked++;
            }
            return blocked;
        }

        [UnityTest]
        public IEnumerator 레거시_칸_판_통로를_캡슐로_쓸어서_지나갈_수_있다()
        {
            // 박스 프로브는 칸 경계에 붙은 벽을 못 본다. 스윕은 본다.
            // 유령 콜라이더가 남아 있다면 이 테스트가 잡아야 한다.
            const float radius = 0.35f;
            const float height = 1.8f;
            const float skin = 0.04f;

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
                Vector3 feet = new Vector3(26.5f, floorY + 1f + skin, z + 0.5f);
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
        public IEnumerator 레거시_칸_플레이어가_들어갈_크기의_방은_전부_통과할_수_있다()
        {
            // 8개 청크가 만나는 꼭짓점(32, -16, 32)을 중심으로 3x3x3 방을 판다.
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
