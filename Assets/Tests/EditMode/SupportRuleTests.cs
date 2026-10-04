using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 지지 판정(<see cref="PlacementGround"/>)의 계약. 설치물 12종이 전부 이 함수 하나를 쓰므로 여기서 "어떤 밀도 모양이 통과하고 어떤 모양이 거부되는가" 를 못 박는다.
    /// 칸 = 1m 정수 칸, 판정은 그 칸 발자국 표본 열 2×2 와 바로 아래 지지 칸만 읽는다 (이웃 칸은 안 본다).
    /// 테스트는 밀도 표본을 직접 써서 모양을 만든다 — 평탄화 도구·호환 층에 기대지 않는다.
    /// </summary>
    public class SupportRuleTests
    {
        GameObject host;
        VoxelWorld world;
        DensityField F => world.Field;

        static readonly Vector3Int Site = new Vector3Int(20, -8, 20);   // 약한 돌 한가운데(자연 지층)

        [SetUp]
        public void Setup() => world = TerrainTestHelpers.NewWorld(out host);

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        // ── 도우미: 표본을 직접 쓴다 ──

        /// <summary>칸 (cx,cy,cz) 의 표본 열 (dx,dz) 에서 층 layer(-2..1: B1,B0,L0,L1)의 밀도를 쓴다.</summary>
        void Set(Vector3Int cell, int dx, int dz, int layer, int density)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            F.Density[DensityField.Index(i0 + dx, j0 + layer, k0 + dz)] = (ushort)density;
        }

        /// <summary>칸 안(L0,L1)을 전부 공기로 만들고 지지 칸(B0,B1)은 b0/b1 밀도로, L0 는 l0 로 쓴다 — 열 4개 전부.</summary>
        void Profile(Vector3Int cell, int b1, int b0, int l0, int l1 = 0)
        {
            for (int dz = 0; dz < 2; dz++)
            for (int dx = 0; dx < 2; dx++)
            {
                Set(cell, dx, dz, -2, b1);
                Set(cell, dx, dz, -1, b0);
                Set(cell, dx, dz, 0, l0);
                Set(cell, dx, dz, 1, l1);
            }
        }

        const int Full = DensityScale.Full;
        const int Quarter = Full / 4;          // 0.25
        const int ThreeQuarter = Full * 3 / 4; // 0.75

        // ── 통과해야 하는 모양 ──

        [Test]
        public void 이진_스테이징_바닥_1_0_위_0은_통과한다()
        {
            Profile(Site, Full, Full, 0);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site, out float dev));
            Assert.AreEqual(0f, dev, 1e-4f);
        }

        [Test]
        public void 평탄화_출력_모양_0_75_와_0_25_는_통과한다()
        {
            Profile(Site, Full, ThreeQuarter, Quarter);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site, out float dev));
            Assert.AreEqual(0f, dev, 1e-4f);
        }

        [TestCase(0.80f)]
        [TestCase(0.90f)]
        [TestCase(1.00f)]
        public void 아래층과_위층의_합이_1이면_등치면이_정확히_칸_바닥이다(float below)
        {
            // 평탄화 도구가 "단단한 바닥 B0 는 그대로 두고 L0 = Full - B0" 로 평면을 만든다 — 광맥처럼 못 바꾸는 바닥 위에서도 평면이 선다.
            int b0 = DensityScale.FromFloat(below);
            Profile(Site, Full, b0, Full - b0);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site, out float dev));
            Assert.AreEqual(0f, dev, 2e-3f);
        }

        [Test]
        public void 자연_광산_윗면_y0_칸은_통과한다()
        {
            // 지표 맨 윗 표본층은 0.75(Full 이 아니다), 그 위 맵 밖 표본은 0.25 — 등치면이 정확히 y=0.
            var top = new Vector3Int(30, 0, 30);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, top, out float dev));
            Assert.AreEqual(0f, dev, 1e-4f);
        }

        [Test]
        public void 지표_바로_위_둘째_칸은_바닥이_없다()
        {
            var floating = new Vector3Int(30, 1, 30);
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, floating));
        }

        [Test]
        public void 입구_착지면_칸은_스테이징_없이_통과한다()
        {
            // 생성이 구운 트렌치 착지면 y=-5 (x 11~15, z 30~33) — 이웃(경사 구간) 표본 열이 -5.25 에서 공기여도 이 칸 자체는 평평하다.
            foreach (var c in new[] { new Vector3Int(11, -5, 31), new Vector3Int(12, -5, 31), new Vector3Int(13, -5, 30), new Vector3Int(14, -5, 32) })
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, c), c.ToString());
        }

        [Test]
        public void 높이가_한_칸_다른_이웃_계단_두_칸은_각자_통과한다()
        {
            // 평탄화 계단: 이 칸은 바닥 y=-8, 동쪽 칸은 바닥 y=-7. 판정은 발자국 열만 봐서 공유 모서리의 둥글림에 영향받지 않는다.
            var a = new Vector3Int(20, -8, 20);
            var b = new Vector3Int(21, -7, 20);
            Profile(a, Full, Full, 0);
            // b: 바닥 평면이 -7 → 지지 칸(21,-8,20)은 고체, 칸(21,-7,20)과 위는 공기. (a 의 위층은 이미 공기)
            Profile(b, Full, Full, 0);
            PlacementGround.Base(new Vector3Int(21, -8, 20), out int i0, out int j0, out int k0);
            for (int dz = 0; dz < 2; dz++)
            for (int dx = 0; dx < 2; dx++)
            {
                F.Density[DensityField.Index(i0 + dx, j0 + 0, k0 + dz)] = Full;
                F.Density[DensityField.Index(i0 + dx, j0 + 1, k0 + dz)] = Full;
            }
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, a));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, b));
        }

        [Test]
        public void 한_열이_허용오차_안으로_살짝_솟아도_통과한다()
        {
            Profile(Site, Full, Full, 0);
            Set(Site, 1, 1, 0, 50);   // L0 = 0.0015 → 등치면 높이 차 약 0.0004m
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));
        }

        // ── 거부해야 하는 모양 ──

        [Test]
        public void 칸_안에_지형이_있으면_Buried()
        {
            // 자연 지층 그대로 — 칸이 고체다.
            Assert.AreEqual(PlacementGround.Verdict.Buried, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 칸_안_표본_하나만_고체여도_Buried()
        {
            Profile(Site, Full, Full, 0);
            Set(Site, 0, 1, 1, Full);   // 위층(L1) 한 표본이 바위
            Assert.AreEqual(PlacementGround.Verdict.Buried, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 지지_칸이_비었으면_NoFloor()
        {
            Profile(Site, 0, 0, 0);
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 바닥_한_열이_파였으면_NoFloor()
        {
            Profile(Site, Full, Full, 0);
            Set(Site, 1, 0, -1, 0);   // B0 한 표본이 공기
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 지지_칸이_얇은_판이면_NoFloor()
        {
            Profile(Site, 0, Full, 0);   // B0 만 고체, 그 아래 B1 은 공기 — 0.5m 얇은 판
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 바닥_한_열이_부분_밀도로_솟으면_Uneven_이고_어긋난_높이를_준다()
        {
            Profile(Site, Full, Full, 0);
            Set(Site, 1, 1, 0, DensityScale.FromFloat(0.4f));   // 공기지만 표면이 0.17m 솟음
            var v = PlacementGround.Evaluate(F, Site, out float dev);
            Assert.AreEqual(PlacementGround.Verdict.Uneven, v);
            Assert.AreEqual(0.1667f, dev, 0.01f);
        }

        [Test]
        public void 바닥_한_열이_가라앉아도_Uneven()
        {
            Profile(Site, Full, ThreeQuarter, Quarter);
            Set(Site, 0, 0, -1, DensityScale.FromFloat(0.6f));   // B0 가 낮다 → 표면이 평면 아래
            Set(Site, 0, 0, 0, 0);
            var v = PlacementGround.Evaluate(F, Site, out float dev);
            Assert.AreEqual(PlacementGround.Verdict.Uneven, v);
            Assert.Greater(dev, PlacementGround.FlatTolerance);
        }

        [Test]
        public void 완만한_경사_바닥은_Uneven()
        {
            // 열마다 표면 높이가 0.1m 씩 다른 경사 (동쪽으로 오를수록 높다). B0=Full, L0 를 부분 밀도로.
            Profile(Site, Full, Full, 0);
            Set(Site, 1, 0, 0, DensityScale.FromFloat(0.28f));
            Set(Site, 1, 1, 0, DensityScale.FromFloat(0.28f));
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 광산_발자국_밖_칸은_OutOfMine()
        {
            Assert.AreEqual(PlacementGround.Verdict.OutOfMine, PlacementGround.Evaluate(F, new Vector3Int(-1, 0, 31)));
            Assert.AreEqual(PlacementGround.Verdict.OutOfMine, PlacementGround.Evaluate(F, new Vector3Int(64, -5, 10)));
            Assert.AreEqual(PlacementGround.Verdict.OutOfMine, PlacementGround.Evaluate(F, new Vector3Int(10, -5, 64)));
        }

        // ── 사유 우선순위 / 문구 ──

        [Test]
        public void 사유_문구는_B1_문구를_그대로_쓴다()
        {
            Assert.AreEqual("블록 안에는 놓을 수 없다", PlacementGround.ReasonOf(PlacementGround.Verdict.Buried));
            Assert.AreEqual("바닥이 필요하다 (고체 블록 위에만)", PlacementGround.ReasonOf(PlacementGround.Verdict.NoFloor));
            StringAssert.Contains("평탄화", PlacementGround.ReasonOf(PlacementGround.Verdict.Uneven));
            Assert.IsNull(PlacementGround.ReasonOf(PlacementGround.Verdict.Ok));
        }

        [Test]
        public void 막힘과_바닥없음이_겹치면_막힘이_먼저다()
        {
            Profile(Site, 0, 0, Full);   // 칸 안도 바위, 바닥도 비었다
            Assert.AreEqual(PlacementGround.Verdict.Buried, PlacementGround.Evaluate(F, Site));
        }

        // ── 느슨한 판정 (지지 소실 스윕) ──

        [Test]
        public void 스윕은_평평하지_않아도_받치는_게_있으면_유지한다()
        {
            Profile(Site, Full, Full, 0);
            Set(Site, 1, 1, 0, DensityScale.FromFloat(0.4f));   // Uneven 이지만
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(F, Site));
            Assert.IsTrue(PlacementGround.SweepOk(F, Site));
        }

        [Test]
        public void 스윕은_바닥_한_열이_사라지면_회수한다()
        {
            Profile(Site, Full, Full, 0);
            Assert.IsTrue(PlacementGround.SweepOk(F, Site));
            Set(Site, 0, 1, -1, 0);
            Assert.IsFalse(PlacementGround.SweepOk(F, Site));
        }

        [Test]
        public void 스윕은_칸이_절반_넘게_묻히면_회수한다()
        {
            Profile(Site, Full, Full, 0);
            for (int dz = 0; dz < 2; dz++)
            for (int dx = 0; dx < 2; dx++)
                Set(Site, dx, dz, 0, Full);   // 아래층 4개 고체 = 8개 중 4개(절반)
            Assert.IsFalse(PlacementGround.SweepOk(F, Site));
        }

        // ── 표본 집합 (굴착 보호가 지킬 것) ──

        [Test]
        public void 소유_표본_범위는_칸과_아래_지지_칸이다()
        {
            PlacementGround.OwnedSamples(Site, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            Assert.AreEqual(2, i1 - i0 + 1, "열 2개");
            Assert.AreEqual(2, k1 - k0 + 1, "열 2개");
            Assert.AreEqual(4, j1 - j0 + 1, "층 4개: B1,B0,L0,L1");

            PlacementGround.Base(Site, out int bi, out int bj, out int bk);
            Assert.AreEqual(bi, i0);
            Assert.AreEqual(bk, k0);
            Assert.AreEqual(bj - 2, j0);
            Assert.AreEqual(bj + 1, j1);
        }

        [Test]
        public void 판정은_소유_표본_밖의_변화에_흔들리지_않는다()
        {
            Profile(Site, Full, Full, 0);
            var before = PlacementGround.Evaluate(F, Site, out float devBefore);
            PlacementGround.OwnedSamples(Site, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);

            // 소유 범위 바깥 한 겹을 전부 공기/고체로 뒤집어도 같은 결과여야 한다.
            for (int k = k0 - 1; k <= k1 + 1; k++)
            for (int j = j0 - 1; j <= j1 + 1; j++)
            for (int i = i0 - 1; i <= i1 + 1; i++)
            {
                bool inside = i >= i0 && i <= i1 && j >= j0 && j <= j1 && k >= k0 && k <= k1;
                if (inside) continue;
                F.Density[DensityField.Index(i, j, k)] = (i + j + k) % 2 == 0 ? (ushort)0 : (ushort)Full;
            }

            Assert.AreEqual(before, PlacementGround.Evaluate(F, Site, out float devAfter));
            Assert.AreEqual(devBefore, devAfter, 1e-6f);
        }

        // ── 재질 도우미 ──

        [Test]
        public void 지지_칸_재질_개수를_센다()
        {
            Profile(Site, Full, Full, 0);
            PlacementGround.Base(Site, out int i0, out int j0, out int k0);
            F.Material[DensityField.Index(i0, j0 - 1, k0)] = (byte)BlockType.IronVein;
            F.Material[DensityField.Index(i0 + 1, j0 - 1, k0)] = (byte)BlockType.IronVein;
            Assert.AreEqual(2, PlacementGround.CountSupportMaterial(F, Site, BlockType.IronVein));
            Assert.AreEqual(0, PlacementGround.CountSupportMaterial(F, Site, BlockType.CopperVein));
        }
    }
}
