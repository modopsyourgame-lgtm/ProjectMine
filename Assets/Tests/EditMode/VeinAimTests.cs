using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 조준한 점 → 광맥 원점 (<see cref="Extractor.TryFindAimedVein"/>). 추출기를 광맥에 붙이는 입력 층의 규칙이다.
    ///
    /// 옛 방식은 조준 칸을 레거시 필드(<c>floor(점 - 우세축 x 0.25)</c>)로 구해 <c>TryGetVeinOriginAt</c> 에 물었다. 그런데 "광맥을 조준했다"(조준 재질 = 가장 가까운
    /// 고체 표본의 재질)는 다른 기준이라, 광맥 가장자리·구가 남긴 껍질 위의 조준점에서는 재질은 광맥인데 그 칸이 광맥 밖이라 원점이 없는 어긋남이 났다.
    /// 새 방식은 재질을 정한 바로 그 표본의 칸을 묻는다 — 조준 재질이 광맥이면 원점은 반드시 나와야 한다.
    ///
    /// 무대: 자연 광맥 둘레를 곡괭이 구(r=0.8)로 무작위하게 파서 부분 밀도 껍질이 광맥 표면 곳곳에 남게 만들고(실제로 파다 만 모양), 그 안에서 광맥 쪽으로 광선을 수천 번 쏜다.
    /// </summary>
    public class VeinAimTests
    {
        GameObject host;
        VoxelWorld world;
        TerrainCarver carver;
        CarveResult result;

        [SetUp]
        public void Setup()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            carver = new TerrainCarver();
            result = new CarveResult();
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        /// <summary>
        /// 둘레를 파도 이웃 광맥·지표·맵 가장자리·입구 트렌치가 안 끼는 광맥. 깊이가 고르게 퍼지도록 count 개를 뽑는다.
        /// </summary>
        List<(Vector3Int origin, BlockType type)> IsolatedVeins(int count)
        {
            var all = new Dictionary<Vector3Int, BlockType>();
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out var o, out var t)) all[o] = t;

            var candidates = new List<(Vector3Int origin, BlockType type)>();
            foreach (var kv in all)
            {
                var o = kv.Key;
                if (o.x < 5 || o.x + 3 > WorldSettings.SizeX - 5 || o.z < 5 || o.z + 3 > WorldSettings.SizeZ - 5) continue;
                if (o.y < WorldSettings.MinY + 5 || o.y + 3 > -5) continue;
                if (o.x < 20 && o.z > 24 && o.z < 40) continue;   // 입구 트렌치(x 2~15, z 30~33) 둘레
                bool crowded = all.Keys.Any(other => other != o
                    && Mathf.Abs(other.x - o.x) <= 4 && Mathf.Abs(other.y - o.y) <= 4 && Mathf.Abs(other.z - o.z) <= 4);   // 맞닿거나 한 칸 안쪽으로 가까운 이웃 광맥
                if (crowded) continue;
                candidates.Add((o, kv.Value));
            }
            candidates.Sort((a, b) => a.origin.y != b.origin.y ? a.origin.y.CompareTo(b.origin.y)
                                    : a.origin.z != b.origin.z ? a.origin.z.CompareTo(b.origin.z) : a.origin.x.CompareTo(b.origin.x));

            // 깊이가 고르게 퍼지도록 균등 간격으로 뽑는다 (같은 광맥을 두 번 뽑지 않는다)
            var picked = new List<(Vector3Int origin, BlockType type)>();
            var seen = new HashSet<Vector3Int>();
            for (int i = 0; i < count && candidates.Count > 0; i++)
            {
                var c = candidates[Mathf.Min(candidates.Count - 1, (int)((i + 0.5f) * candidates.Count / count))];
                if (seen.Add(c.origin)) picked.Add(c);
            }
            return picked;
        }

        /// <summary>구 하나를 끝까지 깎는다 (보호 없음, 드릴 티어 — 암반층에 막히지 않게. 광맥은 어떤 티어로도 안 깎인다).</summary>
        void CarveToEnd(Vector3 center, float radius)
        {
            int guard = 0;
            do { carver.Carve(world, center, radius, 5f, PickaxeTier.Drill, null, null, result); }
            while (result.ChangedSamples > 0 && guard++ < 200);
        }

        [Test]
        public void 광맥_둘레를_무작위로_파도_조준_재질이_광맥이면_원점이_나오고_광맥이_아니면_안_나온다()
        {
            var veins = IsolatedVeins(10);
            Assert.GreaterOrEqual(veins.Count, 8, "무대: 고립된 광맥을 충분히 못 골랐다");

            var rng = new System.Random(20260904);
            int veinHits = 0, otherHits = 0, noHit = 0;
            int newFailures = 0, legacyFailures = 0, legacyWrong = 0;
            int partialNeighbors = 0;
            var legacyExamples = new List<string>();
            var perVein = new System.Text.StringBuilder();

            foreach (var (origin, type) in veins)
            {
                var min = (Vector3)origin;
                var max = min + Vector3.one * VeinDistribution.VeinSize;
                Vector3 center = (min + max) * 0.5f;

                // 광맥 둘레를 구 56개로 무작위하게 판다 — 광맥 표본은 안 깎이므로 광맥은 "구 모양으로 도려낸 기둥" 처럼 남고 이웃 흙에 부분 밀도 껍질이 생긴다.
                for (int s = 0; s < 56; s++)
                {
                    Vector3 c;
                    do
                    {
                        c = center + new Vector3(Range(rng, -3.2f, 3.2f), Range(rng, -3.2f, 3.2f), Range(rng, -3.2f, 3.2f));
                    } while (c.x > min.x - 0.1f && c.x < max.x + 0.1f && c.y > min.y - 0.1f && c.y < max.y + 0.1f && c.z > min.z - 0.1f && c.z < max.z + 0.1f);
                    CarveToEnd(c, 0.8f);
                }

                // 광맥 경계면(밖으로 0.5m)을 둘러싼 표본 중 부분 밀도(공기지만 0 이 아님)인 것 — 껍질이 실제로 생겼는지 센다.
                int partial = 0;
                SampleStage.ForEachInclusive(min - Vector3.one * 0.6f, max + Vector3.one * 0.6f, (n, i, j, k) =>
                {
                    ushort d = world.Field.Density[n];
                    if (d > 0 && d < DensityScale.Iso) partial++;
                });
                partialNeighbors += partial;

                int hitsHere = 0, legacyHere = 0;
                for (int r = 0; r < 4000; r++)
                {
                    // 광선 시작: 광맥 둘레 4.5m 안의 공기 점. 방향: 광맥 육면체 표면의 무작위 점(+약간 흔들림).
                    Vector3 from = center + new Vector3(Range(rng, -4.5f, 4.5f), Range(rng, -4.5f, 4.5f), Range(rng, -4.5f, 4.5f));
                    if (world.Field.Sample(from) >= 0.5f) continue;
                    Vector3 to = RandomPointOnCube(rng, min, max) + new Vector3(Range(rng, -0.3f, 0.3f), Range(rng, -0.3f, 0.3f), Range(rng, -0.3f, 0.3f));
                    if (!VoxelRaycast.Raycast(world, from, to - from, 6f, out var hit)) { noHit++; continue; }

                    bool aimedVein = Extractor.TryFindAimedVein(world, hit.Point, hit.Normal, out var foundOrigin, out var foundType);
                    if (!VeinDistribution.IsVein(hit.Type))
                    {
                        otherHits++;
                        Assert.IsFalse(aimedVein, $"광맥이 아닌 곳({hit.Type} @ {hit.Point})을 조준했는데 광맥 원점이 나왔다");
                        continue;
                    }

                    veinHits++;
                    hitsHere++;
                    if (!aimedVein || foundOrigin != origin || foundType != type)
                    {
                        newFailures++;
                        if (legacyExamples.Count < 3) legacyExamples.Add($"새 방식 실패: 맞은 점 {hit.Point} 법선 {hit.Normal} → {(aimedVein ? foundOrigin.ToString() : "없음")} (기대 {origin})");
                    }

                    // 옛 방식 재현(로그용) — 레거시 칸 = floor(점 - 우세축 x 0.25)
                    Vector3Int axis = AimCell.AxisOf(hit.Normal);
                    Vector3Int legacyCell = new Vector3Int(
                        Mathf.FloorToInt(hit.Point.x - axis.x * AimCell.Inset),
                        Mathf.FloorToInt(hit.Point.y - axis.y * AimCell.Inset),
                        Mathf.FloorToInt(hit.Point.z - axis.z * AimCell.Inset));
                    if (!world.TryGetVeinOriginAt(legacyCell.x, legacyCell.y, legacyCell.z, out var legacyOrigin, out _))
                    {
                        legacyFailures++;
                        legacyHere++;
                        if (legacyExamples.Count < 6) legacyExamples.Add($"옛 방식 실패: 맞은 점 {hit.Point} 법선 {hit.Normal} → 옛 칸 {legacyCell} 은 광맥 밖 (재질은 {hit.Type})");
                    }
                    else if (legacyOrigin != origin) legacyWrong++;
                }
                perVein.AppendLine($"        {type,-11} {origin}: 껍질 표본 {partial}개, 광맥 명중 {hitsHere}회, 옛 방식이 놓친 것 {legacyHere}회");
            }

            Debug.Log($"[검증] 광맥 조준 → 원점 (광맥 {veins.Count}개 둘레를 곡괭이 구 56개씩 무작위로 판 뒤 광선 4000개씩)\n" +
                      perVein +
                      $"        광맥 명중 {veinHits}회 / 다른 재질 명중 {otherHits}회 / 안 맞음 {noHit}회, 광맥 이웃 부분 밀도 표본 합 {partialNeighbors}개\n" +
                      $"        새 방식(조준 재질을 정한 표본의 칸): 원점을 못 찾거나 틀린 것 {newFailures}회\n" +
                      $"        옛 방식(레거시 칸 floor(점-우세축x0.25)) 재현: 광맥 밖 칸이라 원점이 없는 것 {legacyFailures}회 ({100.0 * legacyFailures / System.Math.Max(1, veinHits):0.00}%), 다른 원점이 나온 것 {legacyWrong}회\n" +
                      (legacyExamples.Count > 0 ? "        " + string.Join("\n        ", legacyExamples) : "        (예시 없음)"));

            Assert.Greater(veinHits, 500, "무대: 광맥을 조준한 광선이 너무 적다");
            Assert.Greater(otherHits, 100, "무대: 광맥이 아닌 곳을 조준한 광선이 너무 적다 (대조군)");
            Assert.Greater(partialNeighbors, 50, "무대: 광맥 둘레에 껍질(부분 밀도 표본)이 안 생겼다 — 판 모양이 현실적이지 않다");
            Assert.AreEqual(0, newFailures, "조준 재질이 광맥인데 원점이 안 나오거나 다른 광맥이 나왔다");
        }

        [Test]
        public void 광맥_안에서_시작한_조준과_고체_표본이_없는_곳은_원점이_없다()
        {
            var veins = IsolatedVeins(1);
            Assert.AreEqual(1, veins.Count);
            var (origin, type) = veins[0];

            // 광맥 한가운데 (법선 0 — 시작점이 이미 고체 안): 가장 가까운 표본이 광맥이라 원점이 나온다
            var inside = (Vector3)origin + Vector3.one * 1.5f;
            Assert.IsTrue(Extractor.TryFindAimedVein(world, inside, Vector3.zero, out var o, out var t));
            Assert.AreEqual(origin, o);
            Assert.AreEqual(type, t);

            // 광맥에서 한참 떨어진 공기 한가운데는 고체 표본이 없다
            ClearAround(new Vector3(30f, -2f, 10f));
            Assert.IsFalse(Extractor.TryFindAimedVein(world, new Vector3(30f, -2f, 10f), Vector3.up, out _, out _), "고체 표본이 없는 곳에서 광맥이 나왔다");

            // 월드가 없으면 false
            Assert.IsFalse(Extractor.TryFindAimedVein(null, inside, Vector3.up, out _, out _));
        }

        void ClearAround(Vector3 p)
        {
            CarveToEnd(p, 1.6f);
            CarveToEnd(p + Vector3.up * 1.4f, 1.6f);
        }

        static float Range(System.Random rng, float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);

        static Vector3 RandomPointOnCube(System.Random rng, Vector3 min, Vector3 max)
        {
            int face = rng.Next(6);
            float u = (float)rng.NextDouble(), v = (float)rng.NextDouble();
            switch (face)
            {
                case 0: return new Vector3(min.x, Mathf.Lerp(min.y, max.y, u), Mathf.Lerp(min.z, max.z, v));
                case 1: return new Vector3(max.x, Mathf.Lerp(min.y, max.y, u), Mathf.Lerp(min.z, max.z, v));
                case 2: return new Vector3(Mathf.Lerp(min.x, max.x, u), min.y, Mathf.Lerp(min.z, max.z, v));
                case 3: return new Vector3(Mathf.Lerp(min.x, max.x, u), max.y, Mathf.Lerp(min.z, max.z, v));
                case 4: return new Vector3(Mathf.Lerp(min.x, max.x, u), Mathf.Lerp(min.y, max.y, v), min.z);
                default: return new Vector3(Mathf.Lerp(min.x, max.x, u), Mathf.Lerp(min.y, max.y, v), max.z);
            }
        }
    }
}
