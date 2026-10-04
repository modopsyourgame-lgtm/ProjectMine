using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 조준 칸 순수 함수 <see cref="AimCell.FromHit"/> 의 단위 테스트 (B-2 aim-cell). Unity 월드가 필요 없다 — 점·법선만 넣는다.
    ///
    /// 이 함수는 옛 <c>hit.Block + hit.BlockNormal</c>(= <c>PlayerMiner.PlacementCell</c>)과 **같은 칸**을 내야 한다. 그래서 이 파일은
    ///  (1) 옛 공식을 아래 <see cref="Legacy"/> 에 그대로 옮겨 두고 무작위 점·법선으로 비교하고(공식 수준의 오라클),
    ///  (2) 칸 경계가 어디에 있는지(정수 평면에서 0.25m 떨어진 곳 = 반올림 잡음에 안 흔들린다, 경계 자체는 정수+0.25)를 못 박는다.
    /// 진짜 레이캐스트가 낸 히트로 같은 비교를 하는 쪽은 PlayMode 의 AimCellEquivalenceTests 다.
    /// </summary>
    public class AimCellTests
    {
        const float Noise = 1e-3f;
        static readonly float Diag = Mathf.Sqrt(0.5f);   // 45° 법선의 성분 (0.70710678)

        // ── 옛 공식 (VoxelRaycast.cs 의 Block/BlockNormal + PlayerMiner.PlacementCell) — 오라클 복사본 ──

        static Vector3Int LegacyAxis(Vector3 n)
        {
            if (n.x == 0f && n.y == 0f && n.z == 0f) return Vector3Int.zero;   // 시작점이 고체 안 — 레이캐스트가 명시적으로 0 을 넣었다
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            if (ay >= ax && ay >= az) return new Vector3Int(0, n.y >= 0f ? 1 : -1, 0);
            if (ax >= az) return new Vector3Int(n.x >= 0f ? 1 : -1, 0, 0);
            return new Vector3Int(0, 0, n.z >= 0f ? 1 : -1);
        }

        static Vector3Int Legacy(Vector3 p, Vector3 n)
        {
            Vector3Int axis = LegacyAxis(n);
            var block = new Vector3Int(
                Mathf.FloorToInt(p.x - axis.x * 0.25f),
                Mathf.FloorToInt(p.y - axis.y * 0.25f),
                Mathf.FloorToInt(p.z - axis.z * 0.25f));
            return block + axis;   // PlacementCell = TargetBlock + TargetNormal
        }

        static int Floor(float v) => Mathf.FloorToInt(v);

        // ── 1. 바닥 ──────────────────────────────────────────────────────────

        [Test]
        public void 평평한_바닥은_정수_평면_위_잡음에_안_흔들린다()
        {
            // 평면 y0 에 닿은 조준(맵의 모든 정수 높이 × 칸 안 여러 점 × 점·법선 잡음). 칸 경계는 평면에서 0.25m 떨어져 있다.
            Vector3[] xz = { new Vector3(0.5f, 0f, 0.5f), new Vector3(17.3f, 0f, 41.8f), new Vector3(63.5f, 0f, 0.2f), new Vector3(30.9f, 0f, 63.1f) };
            Vector3[] normals = { Vector3.up, new Vector3(0.05f, 1f, -0.03f).normalized, new Vector3(-0.2f, 0.95f, 0.1f).normalized };

            for (int y0 = WorldSettings.MinY; y0 <= 0; y0++)
            foreach (var c in xz)
            foreach (var n in normals)
            foreach (float dy in new[] { -Noise, 0f, Noise })
            {
                var p = new Vector3(c.x + dy, y0 + dy, c.z - dy);
                var cell = AimCell.FromHit(p, n);
                Assert.AreEqual(new Vector3Int(Floor(p.x), y0, Floor(p.z)), cell, $"y0={y0} p={p} n={n}");
            }
        }

        [Test]
        public void 바닥_칸의_y_경계는_정수_더하기_0_25_이다()
        {
            // 표면이 칸 바닥 평면에서 0.25m 넘게 솟으면 그 칸의 아래층 표본(y0+0.25)이 고체 = PlacementGround 의 Buried → 한 칸 위가 잡혀야 한다.
            for (int y0 = -10; y0 <= -8; y0++)
            {
                Assert.AreEqual(y0, AimCell.FromHit(new Vector3(4.5f, y0 + 0.25f - Noise, 4.5f), Vector3.up).y, $"y0+0.25-1e-3 (y0={y0})");
                Assert.AreEqual(y0 + 1, AimCell.FromHit(new Vector3(4.5f, y0 + 0.25f + Noise, 4.5f), Vector3.up).y, $"y0+0.25+1e-3 (y0={y0})");

                // 반대쪽 끝: 표면이 칸 바닥 평면보다 0.75m 넘게 낮아지면 한 칸 아래로 내려간다.
                Assert.AreEqual(y0, AimCell.FromHit(new Vector3(4.5f, y0 - 0.75f + Noise, 4.5f), Vector3.up).y, $"y0-0.75+1e-3 (y0={y0})");
                Assert.AreEqual(y0 - 1, AimCell.FromHit(new Vector3(4.5f, y0 - 0.75f - Noise, 4.5f), Vector3.up).y, $"y0-0.75-1e-3 (y0={y0})");
            }
        }

        [Test]
        public void 반_칸_계단_윗면은_경계에서_0_25m_떨어져_있어_안_흔들린다()
        {
            // 이진 표본(0/꽉참)이 만드는 표면은 0.5m 의 배수다: y0 와 y0+0.5. 둘 다 칸 경계(+0.25, -0.75)에서 0.25m 안쪽이다.
            for (int y0 = -12; y0 <= -10; y0++)
            foreach (float dy in new[] { -Noise, 0f, Noise })
            {
                Assert.AreEqual(y0 + 1, AimCell.FromHit(new Vector3(8.5f, y0 + 0.5f + dy, 8.5f), Vector3.up).y, $"반 칸 솟은 면 위는 한 칸 위 (y0={y0})");
                Assert.AreEqual(y0, AimCell.FromHit(new Vector3(8.5f, y0 + dy, 8.5f), Vector3.up).y, $"정수 평면 위는 그 칸 (y0={y0})");
                Assert.AreEqual(y0, AimCell.FromHit(new Vector3(8.5f, y0 - 0.5f + dy, 8.5f), Vector3.up).y, $"반 칸 낮은 면도 칸 y0 (지지 표본이 비어 설치는 NoFloor 로 거부된다) (y0={y0})");
            }
        }

        [Test]
        public void 바닥을_맞히면_수평_칸은_맞은_점이_속한_칸이다()
        {
            // 법선이 기울어도(45° 이하) 수평 칸은 법선만큼 밀리지 않는다 — 맞은 점이 있는 칸이다.
            var n = new Vector3(0.6f, 0.8f, -0.4f).normalized;   // y 지배 (|0.8| ≥ |0.6|, |0.4| 정규화 후에도 y 가 가장 크다)
            Assert.AreEqual(Vector3Int.up, AimCell.AxisOf(n));
            var cell = AimCell.FromHit(new Vector3(12.99f, -6f, 3.01f), n);
            Assert.AreEqual(new Vector3Int(12, -6, 3), cell);
            cell = AimCell.FromHit(new Vector3(13.01f, -6f, 2.99f), n);
            Assert.AreEqual(new Vector3Int(13, -6, 2), cell);
        }

        // ── 2. 벽 ────────────────────────────────────────────────────────────

        [Test]
        public void 벽은_정수_평면_위_잡음에_안_흔들리고_벽_앞_칸이_나온다()
        {
            // 벽 평면 w: 고체가 안쪽, 법선이 바깥(공기) 쪽. 벽 앞 칸 = 공기 쪽 이웃.
            for (int w = 3; w <= 9; w++)
            foreach (float d in new[] { -Noise, 0f, Noise })
            {
                // +x 법선: 고체 x<w, 공기 x>w → 앞 칸 x=w.
                Assert.AreEqual(new Vector3Int(w, -5, 7), AimCell.FromHit(new Vector3(w + d, -4.5f + d, 7.5f), Vector3.right), $"+x w={w} d={d}");
                // -x 법선: 고체 x>w, 공기 x<w → 앞 칸 x=w-1.
                Assert.AreEqual(new Vector3Int(w - 1, -5, 7), AimCell.FromHit(new Vector3(w + d, -4.5f + d, 7.5f), Vector3.left), $"-x w={w} d={d}");
                Assert.AreEqual(new Vector3Int(7, -5, w), AimCell.FromHit(new Vector3(7.5f, -4.5f + d, w + d), Vector3.forward), $"+z w={w} d={d}");
                Assert.AreEqual(new Vector3Int(7, -5, w - 1), AimCell.FromHit(new Vector3(7.5f, -4.5f + d, w + d), Vector3.back), $"-z w={w} d={d}");
            }
        }

        [Test]
        public void 벽을_맞히면_높이는_조준한_높이의_칸이다()
        {
            // 옆면은 수직으로 밀지 않는다: 눈높이(바닥 위 1.56m)로 벽을 보면 바닥 위 한 칸 높이의 칸이다 (설계 §5 — 공중 선반이 될 수 있는 이유).
            foreach (float h in new[] { 0.02f, 0.5f, 0.98f, 1.56f })
            {
                var cell = AimCell.FromHit(new Vector3(20f, -10f + h, 9.5f), Vector3.right);
                Assert.AreEqual(new Vector3Int(20, -10 + Floor(h), 9), cell, $"h={h}");
            }
        }

        // ── 3. 천장 ──────────────────────────────────────────────────────────

        [Test]
        public void 천장은_정수_평면_아래_칸이다()
        {
            // 천장 평면 y1: 고체가 위, 법선이 아래. 칸 = 천장 아래 칸 [y1-1, y1].
            for (int y1 = -40; y1 <= -38; y1++)
            foreach (float d in new[] { -Noise, 0f, Noise })
            {
                var cell = AimCell.FromHit(new Vector3(5.5f, y1 + d, 6.5f), Vector3.down);
                Assert.AreEqual(new Vector3Int(5, y1 - 1, 6), cell, $"y1={y1} d={d}");
            }

            // 경계: 천장이 정수-0.25 에서 갈린다 (바닥의 +0.25 와 대칭).
            Assert.AreEqual(-41, AimCell.FromHit(new Vector3(5.5f, -40.25f + Noise, 6.5f), Vector3.down).y, "천장 y1=-40 보다 0.25m 아래 위");
            Assert.AreEqual(-42, AimCell.FromHit(new Vector3(5.5f, -40.25f - Noise, 6.5f), Vector3.down).y, "천장이 y1-0.25 보다 낮으면 한 칸 아래");
        }

        // ── 4. 모서리·경사 ───────────────────────────────────────────────────

        [Test]
        public void 법선이_기운_모서리는_지배_축으로_갈린다()
        {
            // 같은 점, 법선만 달리 — 천장·바닥·벽이 만나는 모서리 근처.
            var p = new Vector3(10.0f, -6.0f, 5.5f);   // x 정수 평면 위의 점

            var floorish = new Vector3(0.6f, 0.8f, 0f);     // y 지배 → 바닥
            var wallish = new Vector3(0.8f, 0.6f, 0f);      // x 지배 → +x 벽
            var wallNeg = new Vector3(-0.8f, 0.6f, 0f);     // x 지배, 음 → -x 벽
            var zWall = new Vector3(0.5f, 0.3f, 0.8f);      // z 지배
            var ceilish = new Vector3(0.3f, -0.9f, 0.3f);   // -y 지배 → 천장

            Assert.AreEqual(new Vector3Int(10, -6, 5), AimCell.FromHit(p, floorish));
            Assert.AreEqual(new Vector3Int(10, -6, 5), AimCell.FromHit(p, wallish));
            Assert.AreEqual(new Vector3Int(9, -6, 5), AimCell.FromHit(p, wallNeg));
            Assert.AreEqual(new Vector3Int(10, -6, 6), AimCell.FromHit(p, zWall));
            Assert.AreEqual(new Vector3Int(10, -7, 5), AimCell.FromHit(p, ceilish));
        }

        [Test]
        public void 정확히_45도_동률은_y_다()
        {
            // 경사를 바닥으로 읽는 쪽이 이긴다 (평탄화 도구가 45° 비탈을 계단으로 맞추는 용도). 성분이 비트 단위로 같을 때 결정적이다.
            var up45 = new Vector3(Diag, Diag, 0f);
            Assert.AreEqual(Vector3Int.up, AimCell.AxisOf(up45));
            Assert.AreEqual(Vector3Int.up, AimCell.AxisOf(new Vector3(-Diag, Diag, 0f)));
            Assert.AreEqual(Vector3Int.up, AimCell.AxisOf(new Vector3(0f, Diag, -Diag)));
            Assert.AreEqual(Vector3Int.down, AimCell.AxisOf(new Vector3(Diag, -Diag, 0f)), "천장 쪽 45° 도 y 가 이기고 부호는 법선 y 를 따른다");
            Assert.AreEqual(Vector3Int.up, AimCell.AxisOf(new Vector3(0.57735f, 0.57735f, 0.57735f)));

            // x–z 동률은 x 가 이긴다.
            Assert.AreEqual(Vector3Int.right, AimCell.AxisOf(new Vector3(Diag, 0f, Diag)));
            Assert.AreEqual(Vector3Int.left, AimCell.AxisOf(new Vector3(-Diag, 0f, Diag)));

            // 같은 점·같은 법선이면 부르는 횟수·점 잡음과 무관하게 같은 칸이다.
            for (int y0 = -9; y0 <= -7; y0++)
            foreach (float d in new[] { -Noise, 0f, Noise })
                Assert.AreEqual(new Vector3Int(14, y0, 3), AimCell.FromHit(new Vector3(14.4f + d, y0 + d, 3.6f - d), up45));
        }

        [Test]
        public void 동률_바로_옆에서는_축이_바뀐다_완충을_넣지_않았다()
        {
            // 알려진 한계를 못 박는다: 옛 공식은 연속이 아니라서 법선의 두 성분이 1e-4 만 달라도 축이 바뀐다.
            // 완충(히스테리시스)을 넣으면 옛 칸과 어긋나므로(PlayMode 오라클) 이 함수는 넣지 않았다 — 필요하면 호출하는 쪽이 이전 칸을 기억한다.
            Assert.AreEqual(Vector3Int.up, AimCell.AxisOf(new Vector3(Diag, Diag + 1e-4f, 0f)));
            Assert.AreEqual(Vector3Int.right, AimCell.AxisOf(new Vector3(Diag + 1e-4f, Diag, 0f)));
        }

        [Test]
        public void 경사_비탈_위를_훑으면_칸이_한_방향으로만_단조롭게_변한다()
        {
            // 법선 45° 평면 y = y0 + (x - 10): 점을 따라 조금씩 올라간다. 칸 y 는 줄어들지 않고 한 번에 한 칸씩만 오른다(잡음이 있어도).
            var n = new Vector3(-Diag, Diag, 0f);
            int prevY = int.MinValue;
            for (float x = 10f; x <= 14f; x += 0.01f)
            foreach (float d in new[] { -Noise, Noise })
            {
                var p = new Vector3(x, -20f + (x - 10f) + d, 5.5f);
                var cell = AimCell.FromHit(p, n);
                Assert.AreEqual(Floor(p.y + 0.75f), cell.y, $"x={x}");
                Assert.AreEqual(Floor(p.x), cell.x);
                if (prevY != int.MinValue) Assert.LessOrEqual(Mathf.Abs(cell.y - prevY), 1, $"x={x}: 칸이 두 칸 뛰었다");
                prevY = cell.y;
            }
        }

        // ── 5. 퇴화 입력 ─────────────────────────────────────────────────────

        [Test]
        public void 법선이_0_이면_점이_속한_칸이다()
        {
            // 시작점이 이미 고체 안일 때 옛 레이캐스트가 주던 약속: Block=floor(origin), BlockNormal=0.
            Assert.AreEqual(Vector3Int.zero, AimCell.AxisOf(Vector3.zero));
            Assert.AreEqual(new Vector3Int(3, -5, 7), AimCell.FromHit(new Vector3(3.2f, -4.1f, 7.9f), Vector3.zero));
            Assert.AreEqual(new Vector3Int(-1, -1, -1), AimCell.FromHit(new Vector3(-0.001f, -0.999f, -0.5f), Vector3.zero));
        }

        [Test]
        public void NaN_법선은_영벡터로_다룬다()
        {
            Assert.AreEqual(Vector3Int.zero, AimCell.AxisOf(new Vector3(float.NaN, 1f, 0f)));
            Assert.AreEqual(new Vector3Int(2, 3, 4), AimCell.FromHit(new Vector3(2.5f, 3.5f, 4.5f), new Vector3(float.NaN, float.NaN, float.NaN)));
        }

        // ── 6. 옛 공식과의 동치 / 평행이동 불변 ──────────────────────────────

        [Test]
        public void 무작위_점과_법선에서_옛_공식과_칸이_같다()
        {
            var rng = new System.Random(20261004);
            int n = 0;
            for (int i = 0; i < 100000; i++)
            {
                var p = new Vector3((float)(rng.NextDouble() * 64), (float)(rng.NextDouble() * 64 - 64), (float)(rng.NextDouble() * 64));
                Vector3 normal;
                switch (i % 4)
                {
                    case 0: normal = RandomUnit(rng); break;
                    case 1: normal = QuantizedUnit(rng, 4); break;      // 성분이 {0, ±0.25, …} 격자 위 — 동률이 잦다
                    case 2: normal = AxisAligned(rng); break;
                    default: normal = Vector3.zero; break;
                }

                var expected = Legacy(p, normal);
                var actual = AimCell.FromHit(p, normal);
                if (expected != actual)
                    Assert.Fail($"i={i} p={p:F4} n={normal:F4}: 옛 {expected}, 새 {actual}");
                if (LegacyAxis(normal) != AimCell.AxisOf(normal))
                    Assert.Fail($"i={i} n={normal:F4}: 옛 축 {LegacyAxis(normal)}, 새 축 {AimCell.AxisOf(normal)}");
                n++;
            }
            Assert.AreEqual(100000, n);
        }

        [Test]
        public void 정수_칸만큼_옮기면_칸도_그만큼_옮겨진다()
        {
            var rng = new System.Random(77);
            for (int i = 0; i < 20000; i++)
            {
                // 점을 1/1024 격자에 둔다 — 정수를 더하고 0.25 를 빼는 부동소수 연산이 정확해서 경계 반올림 때문에 흔들리지 않는다.
                var p = new Vector3(Quantize(rng.NextDouble() * 32), Quantize(rng.NextDouble() * 32 - 64), Quantize(rng.NextDouble() * 32));
                var normal = i % 5 == 4 ? Vector3.zero : RandomUnit(rng);
                var shift = new Vector3Int(rng.Next(0, 30), rng.Next(0, 30), rng.Next(0, 30));
                Assert.AreEqual(AimCell.FromHit(p, normal) + shift, AimCell.FromHit(p + shift, normal), $"i={i} p={p:F4} n={normal:F4} shift={shift}");
            }
        }

        // ── 7. 첫 초안과 어긋나는 사례 (왜 옛 공식을 따랐는가) ───────────────

        /// <summary>설계 문서 §5 의 첫 초안. 버린 규칙이다 — 옛 칸과 어긋나는 조준이 있어서(아래 테스트).</summary>
        static Vector3Int Draft(Vector3 p, Vector3 n)
        {
            if (n.y >= 0.5f) return new Vector3Int(Floor(p.x + n.x * 0.25f), Floor(p.y + 0.5f), Floor(p.z + n.z * 0.25f));
            if (n.y <= -0.5f) return new Vector3Int(Floor(p.x + n.x * 0.25f), Floor(p.y + n.y * 0.25f), Floor(p.z + n.z * 0.25f));
            return new Vector3Int(Floor(p.x + n.x * 0.25f), Floor(p.y), Floor(p.z + n.z * 0.25f));
        }

        [Test]
        public void 첫_초안은_표면이_0_25에서_0_5m_솟은_바닥에서_막힌_칸을_겨눈다()
        {
            // 표면 y0+0.4: 칸 y0 의 아래층 표본(y0+0.25)이 고체다 → 칸 y0 는 Buried, 올바른 조준 칸은 y0+1.
            var p = new Vector3(6.5f, -20f + 0.4f, 6.5f);
            Assert.AreEqual(-19, AimCell.FromHit(p, Vector3.up).y, "새 함수는 한 칸 위");
            Assert.AreEqual(-19, Legacy(p, Vector3.up).y, "옛 공식도 한 칸 위");
            Assert.AreEqual(-20, Draft(p, Vector3.up).y, "초안은 파묻힌 칸 y0 를 겨눈다 — 버린 이유");
        }

        [Test]
        public void 첫_초안은_기운_바닥에서_맞은_점이_없는_이웃_칸으로_밀린다()
        {
            // 기울기 ~30° 비탈의 점 (x=6.95): 초안은 법선 수평 성분(0.5)×0.25 만큼 밀어 이웃 칸(7)으로 간다. 맞은 점은 칸 6 안에 있다.
            var n = new Vector3(0.5f, 0.866f, 0f);
            var p = new Vector3(6.95f, -9.9f, 4.5f);
            Assert.AreEqual(6, AimCell.FromHit(p, n).x);
            Assert.AreEqual(7, Draft(p, n).x, "초안은 맞은 점이 없는 이웃 칸");
        }

        // ── 도우미 ───────────────────────────────────────────────────────────

        static float Quantize(double v) => Mathf.Round((float)v * 1024f) / 1024f;

        static Vector3 RandomUnit(System.Random rng)
        {
            Vector3 v;
            do { v = new Vector3((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)); }
            while (v.sqrMagnitude < 1e-3f);
            return v.normalized;
        }

        /// <summary>성분을 1/steps 격자로 반올림한 뒤 정규화 — 두 성분이 정확히 같은 법선(동률)이 흔하다. 모두 0 이면 위쪽.</summary>
        static Vector3 QuantizedUnit(System.Random rng, int steps)
        {
            var v = RandomUnit(rng);
            var q = new Vector3(Mathf.Round(v.x * steps), Mathf.Round(v.y * steps), Mathf.Round(v.z * steps));
            return q == Vector3.zero ? Vector3.up : q.normalized;
        }

        static Vector3 AxisAligned(System.Random rng)
        {
            int a = rng.Next(0, 3);
            float s = rng.Next(0, 2) == 0 ? 1f : -1f;
            return a == 0 ? new Vector3(s, 0f, 0f) : a == 1 ? new Vector3(0f, s, 0f) : new Vector3(0f, 0f, s);
        }
    }
}
