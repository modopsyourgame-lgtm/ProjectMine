using System.Collections.Generic;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 처음 상태(pristine)의 밀도 지형을 만든다. (좌표, 시드) 만의 결정론적 함수라 세이브는 이 결과와 다른 표본만 저장한다.
    ///
    /// 만드는 순서:
    ///  1. 지층 — 깊이별 재질(<see cref="WorldSettings.BlockAtDepth"/>, 암반 A/B/C·바닥 포함)과 꽉 찬 밀도.
    ///  2. 광산 입구 트렌치 — 부호 있는 거리로 파낸다(경사로·벽·착지면이 계단 없이 정확한 평면에 놓인다).
    ///  3. 광맥 — 옛 3x3x3 광맥 자리에 광맥 재질만 칠한다. 깎이지 않는 덩어리로 남고, 추출기가 윗면에 붙는다(SPEC 11장).
    ///  4. 광석 덩어리 — 깊이별 광석 **부피 비율**이 옛 칸당 확률(<see cref="OreDistribution"/>)과 같도록 덩어리를 흩뿌린다.
    ///
    /// 4번의 요점: 옛 월드는 칸마다 독립 해시라 광석이 낱개(75%가 1칸짜리)였다. 새 월드는 크기가 다양한 덩어리지만
    /// 광석 1개 = 광석 재질 1m³ 로 두고 깊이별 부피 비율을 그대로 맞추므로, 같은 부피를 깎으면 같은 기대 개수가 나온다(경제 보존).
    /// </summary>
    public static class TerrainGenerator
    {
        // ── 광석 덩어리 튜닝 (모두 SPEC 20장에 기록, 손맛에 맞춰 바꾸는 값) ──

        /// <summary>덩어리 크기 등급: 반지름 범위(m)와 개수 비중. 합이 1.</summary>
        public struct LumpClass
        {
            public float MinRadius, MaxRadius, Weight;
            public LumpClass(float min, float max, float weight) { MinRadius = min; MaxRadius = max; Weight = weight; }
        }

        /// <summary>
        /// 소(0.5~0.7m, 약 0.5~1.4m³) 55% / 중(0.8~1.1m, 2~5.6m³) 35% / 대(1.2~1.6m, 7~17m³) 10%.
        /// 개수는 소형이 많지만 부피는 중·대형이 대부분을 차지해서(약 90%) "큰 덩어리를 찾으면 크게 번다" 가 성립한다.
        /// 덩어리마다 작은 혹(위성 구)을 0~2개 붙여 둥글둥글하지 않고 울퉁불퉁하게 만든다.
        /// </summary>
        public static readonly LumpClass[] LumpClasses =
        {
            new LumpClass(0.50f, 0.70f, 0.55f),
            new LumpClass(0.80f, 1.10f, 0.35f),
            new LumpClass(1.20f, 1.60f, 0.10f),
        };

        /// <summary>광석 1개에 해당하는 광석 재질 부피 (m³). 옛 "블록 1개(1m³) = 광석 1개" 와 같다.</summary>
        public const float OreVolumePerItem = 1f;

        /// <summary>깊이 슬랩 두께(깊이 단위). 슬랩마다 목표 부피를 맞춰 깊이별 비율이 곡선을 따라가게 한다.</summary>
        const int SlabDepths = 2;
        const int SlabLayers = SlabDepths * WorldSettings.SamplesPerMeter;
        const int SlabCount = WorldSettings.Depth / SlabDepths;

        /// <summary>광맥 모서리 둥글림 반지름 (m). 3m 정육면체의 모서리를 이만큼 깎아 "바위 덩어리" 로 보이게 한다.</summary>
        const float VeinCornerRadius = 0.45f;

        // ── 트렌치 형상 (SurfaceWorld 상수와 같은 값) ──

        /// <summary>
        /// 경사로 박스(윗면)보다 터레인 바닥을 이만큼 낮춘다 — 같은 평면이면 Z-파이팅이 난다. 처음엔 0.08 이었다(지표 바로 아래 첫 표본 층은
        /// 맵 위쪽 공기 층과 보간되어 표면이 최대 0.03m 올라붙는다 — 실측 -0.137 vs 계획 -0.189). 그런데 0.08 로는 벽과 바닥이 만나는
        /// 안쪽 모서리의 Surface Nets 둥글림(0.1~0.2m 솟음)이 박스 윗면을 뚫고 올라와 경사로 가장자리가 톱니로 보였다(shots 갈래 실측).
        /// 0.30 → 0.55 로도 벽 밑에 0.5m 주기 톱니가 남았다(벽 밑 정점의 밝은 색이 위 정점 줄까지 번진다) — 0.9 로 낮추고 박스를 1.2 두께로 키워
        /// (수직 1.37) 바닥이 박스 안에 묻히게 했다. 경사로 끝(x=11)·시작(x=2)의 단차는 박스 끝 모서리 아래의 닫힌 틈이라 안 보인다.
        /// 박스는 벽 속으로 <see cref="SurfaceWorld.RampWallEmbed"/> 만큼 더 넓게 박는다.
        /// </summary>
        const float RampClearance = 0.90f;

        public static void Generate(DensityField field, int seed)
        {
            FillStrata(field);
            CarveEntrance(field);
            StampVeins(field, seed);
            StampOreLumps(field, seed);
        }

        // ── 1. 지층 ──

        static void FillStrata(DensityField field)
        {
            int layer = DensityField.SX * DensityField.SZ;
            for (int j = 0; j < DensityField.SY; j++)
            {
                float y = WorldSettings.SampleCenterY(j);
                ushort density = DensityScale.FromSignedDistance(y);   // 맨 윗층(y=-0.25)만 0.75, 나머지는 꽉 참
                int depth = DepthOfLayer(j);
                byte mat = (byte)WorldSettings.BlockAtDepth(depth);

                int start = j * layer;
                for (int n = 0; n < layer; n++)
                {
                    field.Density[start + n] = density;
                    field.Material[start + n] = mat;
                }
            }
        }

        /// <summary>표본 층 j 의 깊이 (층 두께 1m = 표본 SamplesPerMeter 층).</summary>
        public static int DepthOfLayer(int j) => WorldSettings.Depth - 1 - j / WorldSettings.SamplesPerMeter;

        // ── 2. 광산 입구 트렌치 ──

        /// <summary>
        /// 트렌치 공기 영역의 부호 있는 거리 (m, 안쪽이 음수). 두 상자의 합집합이다.
        ///  C1: x∈[2,11] — 바닥은 경사로 윗면(y=-5(x-2)/9)보다 <see cref="RampClearance"/> 아래 평면.
        ///  C2: x∈[11,15] — 착지면 y=-5 (플레이어가 걷는 진짜 바닥).
        /// 폭은 z∈[30,33). 위쪽은 하늘로 열려 있다.
        /// </summary>
        public static float EntranceSignedDistance(float x, float y, float z)
        {
            float x0 = SurfaceWorld.TrenchStartX;
            float xRamp = SurfaceWorld.TrenchEndX;
            float xEnd = SurfaceWorld.TrenchEndX + SurfaceWorld.LandingRun + 1;
            float z0 = SurfaceWorld.TrenchMinZ;
            float z1 = SurfaceWorld.TrenchMaxZ + 1;
            float depth = SurfaceWorld.TrenchDepth;

            float sdz = Mathf.Max(z0 - z, z - z1);

            // 경사로 구간. 바닥 평면의 수직 거리 = 높이차 x cos(경사각).
            float slope = depth / (xRamp - x0);                       // 5/9
            float cos = 1f / Mathf.Sqrt(1f + slope * slope);
            float floor1 = -slope * (x - x0) - RampClearance;
            float sd1 = Mathf.Max(Mathf.Max(x0 - x, x - xRamp), Mathf.Max(sdz, (floor1 - y) * cos));

            // 착지 구간
            float sd2 = Mathf.Max(Mathf.Max(xRamp - x, x - xEnd), Mathf.Max(sdz, -depth - y));

            return Mathf.Min(sd1, sd2);
        }

        static void CarveEntrance(DensityField field)
        {
            int i0 =Mathf.Max(0, WorldSettings.SampleIndexOf(SurfaceWorld.TrenchStartX - 1f));
            int i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(SurfaceWorld.TrenchEndX + SurfaceWorld.LandingRun + 2f));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(SurfaceWorld.TrenchMinZ - 1f));
            int k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(SurfaceWorld.TrenchMaxZ + 2f));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(-SurfaceWorld.TrenchDepth - 1.5f));
            int j1 = DensityField.SY - 1;

            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float sd = EntranceSignedDistance(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                ushort cavity = DensityScale.FromFloat(0.5f + sd);   // 안쪽(sd<0)이면 0.5 미만 = 공기
                int n = DensityField.Index(i, j, k);
                if (cavity < field.Density[n]) field.Density[n] = cavity;
            }
        }

        // ── 3. 광맥 ──

        static void StampVeins(DensityField field, int seed)
        {
            // 광맥 셀 전부를 훑는다 (셀 6x5x6 → 약 1,600개).
            int cellsX = Mathf.CeilToInt(WorldSettings.SizeX / (float)VeinDistribution.CellX);
            int cellsZ = Mathf.CeilToInt(WorldSettings.SizeZ / (float)VeinDistribution.CellZ);
            int cyMin = Mathf.FloorToInt(WorldSettings.MinY / (float)VeinDistribution.CellY);
            int cyMax = Mathf.FloorToInt((WorldSettings.MaxYExclusive - 1) / (float)VeinDistribution.CellY);

            for (int cy = cyMin; cy <= cyMax; cy++)
            for (int cz = 0; cz < cellsZ; cz++)
            for (int cx = 0; cx < cellsX; cx++)
            {
                if (!VeinDistribution.TryGetVein(new Vector3Int(cx, cy, cz), seed, out Vector3Int origin, out BlockType type))
                    continue;
                StampVein(field, origin, type);
            }
        }

        /// <summary>origin 은 광맥 3x3x3 의 최소 모서리다. 중심 기준 모서리를 둥글린 상자 안의 표본에 광맥 재질을 칠한다.</summary>
        public static void StampVein(DensityField field, Vector3Int origin, BlockType type)
        {
            float half = VeinDistribution.VeinSize * 0.5f;
            var center = new Vector3(origin.x + half, origin.y + half, origin.z + half);
            float inner = half - VeinCornerRadius;

            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(center.x - half));
            int i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(center.x + half));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(center.z - half));
            int k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(center.z + half));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(center.y - half));
            int j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(center.y + half));

            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float dx = Mathf.Abs(WorldSettings.SampleCenter(i) - center.x) - inner;
                float dy = Mathf.Abs(WorldSettings.SampleCenterY(j) - center.y) - inner;
                float dz = Mathf.Abs(WorldSettings.SampleCenter(k) - center.z) - inner;
                float ox = Mathf.Max(dx, 0f), oy = Mathf.Max(dy, 0f), oz = Mathf.Max(dz, 0f);
                float sd = Mathf.Sqrt(ox * ox + oy * oy + oz * oz) - VeinCornerRadius;   // 둥근 상자의 부호 있는 거리 (바깥만 정확)
                if (sd > 0f) continue;
                field.Material[DensityField.Index(i, j, k)] = (byte)type;
            }
        }

        // ── 4. 광석 덩어리 ──

        struct Rng
        {
            uint s;
            public Rng(uint seed) { s = seed == 0 ? 0x9E3779B9u : seed; Next(); Next(); }

            uint Next()
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                return s;
            }

            public float Unit() => (Next() & 0xFFFFFFu) / 16777216f;
            public float Range(float a, float b) => a + (b - a) * Unit();
        }

        static uint Mix(int seed, int a, int b)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)seed) * 16777619u;
                h = (h ^ (uint)a) * 16777619u;
                h = (h ^ (uint)b) * 16777619u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
                return h;
            }
        }

        /// <summary>구 하나(덩어리의 혹).</summary>
        struct Lobe
        {
            public float X, Y, Z, R;
        }

        static void StampOreLumps(DensityField field, int seed)
        {
            // 층(표본 층 j)별로 광석을 품을 수 있는 칸(호스트 지층 + 고체 + 아직 광석/광맥 아님) 수.
            var hostPerLayer = new int[DensityField.SY];
            for (int j = 0; j < DensityField.SY; j++)
            {
                int count = 0;
                int start = j * DensityField.SX * DensityField.SZ;
                for (int n = 0; n < DensityField.SX * DensityField.SZ; n++)
                    if (IsHost(field, start + n)) count++;
                hostPerLayer[j] = count;
            }

            var lobes = new Lobe[4];
            var placed = new int[SlabCount];
            var target = new double[SlabCount];
            var stampBuffer = new List<int>(256);

            for (int b = 0; b < OreDistribution.Bands.Length; b++)
            {
                OreDistribution.Band band = OreDistribution.Bands[b];
                System.Array.Clear(placed, 0, placed.Length);

                // 슬랩마다 목표 = 층별 (등장 확률 x 호스트 칸 수) 의 합.
                double total = 0;
                for (int slab = 0; slab < SlabCount; slab++)
                {
                    double t = 0;
                    int jBottom = SlabBottomLayer(slab);
                    for (int l = 0; l < SlabLayers; l++)
                    {
                        int j = jBottom + l;
                        t += OreDistribution.ChanceAt(band, DepthOfLayer(j)) * hostPerLayer[j];
                    }
                    target[slab] = t;
                    total += t;
                }
                if (total < 0.5) continue;

                // 슬랩을 **남은 부족분에 비례해** 골라 덩어리를 하나씩 박는다. 덩어리는 슬랩 경계를 넘어 번지는데, 슬랩을 위에서
                // 아래로 차례로 채우면 아래 슬랩의 덩어리가 위 슬랩으로 번진 몫이 위 슬랩의 목표를 계속 넘겨 총량이 25% 쯤 부풀었다
                // (실측). 부족분이 남은 슬랩에서만 뽑으면 번진 몫이 그 슬랩의 부족분을 줄여 총량이 목표에 맞는다.
                var rng = new Rng(Mix(seed, 0x0DE5 + b, 0));
                int maxAttempts = 4000 + (int)total;   // 호스트가 바닥나도 무한 루프를 돌지 않게 (퇴짜 맞은 시도도 센다)
                int rejected = 0;
                for (int attempt = 0; attempt < maxAttempts; attempt++)
                {
                    double deficitSum = 0;
                    for (int slab = 0; slab < SlabCount; slab++) deficitSum += System.Math.Max(0.0, target[slab] - placed[slab]);
                    if (deficitSum < 0.5) break;

                    double pick = rng.Unit() * deficitSum;
                    int chosen = SlabCount - 1;
                    for (int slab = 0; slab < SlabCount; slab++)
                    {
                        pick -= System.Math.Max(0.0, target[slab] - placed[slab]);
                        if (pick <= 0) { chosen = slab; break; }
                    }

                    float radius = PickRadius(ref rng);
                    int lobeCount = BuildLobes(ref rng, radius, SlabBottomLayer(chosen), lobes);

                    // 같은 종류의 기존 덩어리와 맞닿는 자리는 퇴짜 놓는다 — 안 그러면 광석이 많은 깊이(구리 17.5%)에서 덩어리가
                    // 이어져 수백 m³ 짜리 거대한 한 덩어리가 된다(실측: 최대 1,107m³). 연속으로 StrictRetries 번 퇴짜 맞으면
                    // 맞닿아도 받아서 목표 부피를 채운다(경제가 광석 부피 비율에 걸려 있다).
                    bool strict = rejected < StrictRetries;
                    if (!StampLump(field, band, lobes, lobeCount, placed, strict, stampBuffer)) { rejected++; continue; }
                    rejected = 0;
                }
            }
        }

        /// <summary>같은 종류 광석 덩어리끼리 맞닿지 않게 퇴짜 놓는 연속 시도 횟수. 이 횟수를 넘으면 맞닿아도 받는다.</summary>
        const int StrictRetries = 6;

        /// <summary>슬랩의 가장 낮은 표본 층 j.</summary>
        static int SlabBottomLayer(int slab) => (WorldSettings.Depth - (slab + 1) * SlabDepths) * WorldSettings.SamplesPerMeter;

        static float PickRadius(ref Rng rng)
        {
            float r = rng.Unit();
            float acc = 0f;
            for (int i = 0; i < LumpClasses.Length; i++)
            {
                acc += LumpClasses[i].Weight;
                if (r < acc || i == LumpClasses.Length - 1)
                    return rng.Range(LumpClasses[i].MinRadius, LumpClasses[i].MaxRadius);
            }
            return LumpClasses[0].MinRadius;
        }

        /// <summary>
        /// 덩어리 형태: 주 구 하나 + 반지름에 따라 위성 구 0~2개. 중심은 슬랩 안(y)과 맵 전체(x,z)에서 뽑는다.
        /// </summary>
        static int BuildLobes(ref Rng rng, float radius, int slabJBottom, Lobe[] lobes)
        {
            float yBottom = WorldSettings.SampleCenterY(slabJBottom) - WorldSettings.SampleSize * 0.5f;
            float cx = rng.Range(0f, WorldSettings.SizeX);
            float cz = rng.Range(0f, WorldSettings.SizeZ);
            float cy = rng.Range(yBottom, yBottom + SlabDepths);

            lobes[0] = new Lobe { X = cx, Y = cy, Z = cz, R = radius };
            int count = 1;
            int satellites = radius > 1.0f ? 2 : (radius > 0.65f ? 1 : 0);
            for (int s = 0; s < satellites; s++)
            {
                // 균일한 방향: 단위 구 안의 점을 거절 샘플링한 뒤 정규화
                Vector3 dir;
                do { dir = new Vector3(rng.Range(-1f, 1f), rng.Range(-1f, 1f), rng.Range(-1f, 1f)); }
                while (dir.sqrMagnitude > 1f || dir.sqrMagnitude < 0.01f);
                dir.Normalize();

                float off = rng.Range(0.55f, 0.9f) * radius;
                lobes[count++] = new Lobe
                {
                    X = cx + dir.x * off, Y = cy + dir.y * off, Z = cz + dir.z * off,
                    R = radius * rng.Range(0.5f, 0.75f),
                };
            }
            return count;
        }

        /// <summary>
        /// 덩어리 하나를 칠한다. strict 면 칠할 표본 중 하나라도 같은 종류 광석과 6방향으로 맞닿으면 아무것도 칠하지 않고 false.
        /// </summary>
        static bool StampLump(DensityField field, OreDistribution.Band band, Lobe[] lobes, int lobeCount, int[] placedPerSlab,
                              bool strict, List<int> buffer)
        {
            buffer.Clear();
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int l = 0; l < lobeCount; l++)
            {
                minX = Mathf.Min(minX, lobes[l].X - lobes[l].R); maxX = Mathf.Max(maxX, lobes[l].X + lobes[l].R);
                minY = Mathf.Min(minY, lobes[l].Y - lobes[l].R); maxY = Mathf.Max(maxY, lobes[l].Y + lobes[l].R);
                minZ = Mathf.Min(minZ, lobes[l].Z - lobes[l].R); maxZ = Mathf.Max(maxZ, lobes[l].Z + lobes[l].R);
            }

            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(minX)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(maxX));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(minZ)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(maxZ));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(minY)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(maxY));

            for (int j = j0; j <= j1; j++)
            {
                float y = WorldSettings.SampleCenterY(j);
                int depth = WorldSettings.Depth - 1 - j / WorldSettings.SamplesPerMeter;
                // 덩어리(위성 구 포함)는 중심에서 2m 넘게 뻗을 수 있다 — 등장 깊이(구리 3 / 철 12 / 금 27 / 다이아·에메랄드 40)보다
                // 얕은 곳으로 번지면 "광석은 이 깊이부터" 규칙이 깨지므로 그 표본은 칠하지 않는다.
                if (depth < band.MinDepth) continue;
                for (int k = k0; k <= k1; k++)
                {
                    float z = WorldSettings.SampleCenter(k);
                    for (int i = i0; i <= i1; i++)
                    {
                        float x = WorldSettings.SampleCenter(i);
                        bool inside = false;
                        for (int l = 0; l < lobeCount && !inside; l++)
                        {
                            float dx = x - lobes[l].X, dy = y - lobes[l].Y, dz = z - lobes[l].Z;
                            inside = dx * dx + dy * dy + dz * dz < lobes[l].R * lobes[l].R;
                        }
                        if (!inside) continue;

                        int n = DensityField.Index(i, j, k);
                        if (!IsHost(field, n)) continue;
                        if (strict && TouchesSameOre(field, band.Ore, i, j, k)) return false;
                        buffer.Add(n);
                    }
                }
            }

            for (int s = 0; s < buffer.Count; s++)
            {
                int n = buffer[s];
                field.Material[n] = (byte)band.Ore;
                int j = n / (DensityField.SX * DensityField.SZ);
                placedPerSlab[(WorldSettings.Depth - 1 - j / WorldSettings.SamplesPerMeter) / SlabDepths]++;
            }
            return buffer.Count > 0;
        }

        static bool TouchesSameOre(DensityField field, BlockType ore, int i, int j, int k)
        {
            byte m = (byte)ore;
            return (i > 0 && field.Material[DensityField.Index(i - 1, j, k)] == m)
                || (i < DensityField.SX - 1 && field.Material[DensityField.Index(i + 1, j, k)] == m)
                || (j > 0 && field.Material[DensityField.Index(i, j - 1, k)] == m)
                || (j < DensityField.SY - 1 && field.Material[DensityField.Index(i, j + 1, k)] == m)
                || (k > 0 && field.Material[DensityField.Index(i, j, k - 1)] == m)
                || (k < DensityField.SZ - 1 && field.Material[DensityField.Index(i, j, k + 1)] == m);
        }

        /// <summary>광석을 품을 수 있는 칸인가: 고체 + 호스트 지층 재질(암반·광석·광맥이 아님).</summary>
        static bool IsHost(DensityField field, int n) =>
            field.Density[n] >= DensityScale.Iso && OreDistribution.CanHostOre((BlockType)field.Material[n]);

        // ── 생성 지문 ──

        /// <summary>
        /// 지형 전체(밀도+재질)의 FNV-1a 해시. 세이브에 넣어 두고, 생성 규칙(덩어리 분포·밀도 규약 등)을 손맛 조절로
        /// 바꾼 뒤 옛 파일이 다른 지형 위에 조용히 얹히지 않게 불러올 때 대조한다.
        /// </summary>
        public static uint Fingerprint(DensityField field)
        {
            unchecked
            {
                uint h = 2166136261u;
                var d = field.Density;
                var m = field.Material;
                for (int n = 0; n < d.Length; n++)
                {
                    h = (h ^ d[n]) * 16777619u;
                    h = (h ^ m[n]) * 16777619u;
                }
                return h;
            }
        }
    }
}
