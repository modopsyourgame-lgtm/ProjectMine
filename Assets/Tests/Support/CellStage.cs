using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 테스트 무대 도우미 — **1m 정수 칸(Vector3Int)** 단위로 밀도 지형을 읽고 쓴다. 옛 <c>VoxelWorld.SetBlock/GetBlock/CountSolid</c>
    /// (B-1 호환 층)의 테스트 전용 1:1 대체다. 호환 층이 사라져도 이 클래스만 남아 설치물·이동·조준 테스트가 무대를 만든다.
    ///
    /// 규약 (세 헬퍼가 규약이 달라 생기던 off-by-one 을 여기서 끊는다):
    ///  - 칸 (x,y,z) = [x,x+1]x[y,y+1]x[z,z+1]. 칸 하나 = 표본 <see cref="WorldSettings.SamplesPerMeter"/>^3 개(2x2x2).
    ///    표본 범위는 옛 SetBlock 과 같은 식으로 센다: i0 = x*SamplesPerMeter, j0 = (y-MinY)*SamplesPerMeter. **리터럴 2 를 쓰지 않는다.**
    ///  - float 상자를 받지 않는다 — 정수 칸만. 그래서 양끝 포함/반열림 경계 규약 차이가 끼어들 틈이 없다.
    ///  - 쓰기는 호출 뒤 <see cref="VoxelWorld.MarkDirtyRange"/> 까지 한다(바뀐 게 있을 때만). <see cref="VoxelWorld.FlushDirtyChunks"/> 는 호출자 몫이다(옛 SetBlock 과 같다).
    ///  - 맵 밖 칸(<see cref="WorldSettings.InBounds"/> 가 거짓)은 옛 SetBlock 처럼 **건드리지 않는다**(단일 칸은 false). 상자는 맵에 걸친 부분만 쓴다.
    ///    그래서 지표 위 칸(y ≥ 0)을 <see cref="ClearColumn"/> 으로 비워도 안전하다.
    ///  - NUnit 을 쓰지 않는다 — EditMode·PlayMode 테스트 어셈블리가 같이 참조하는 순수 도우미다.
    ///
    /// **지표층 함정 (y = -1 칸):** 자연 지형의 맨 윗 표본층(y=-0.25)은 밀도 0.75 다(Full 이 아니다). 위 공기 표본(맵 밖, 0.25)과 보간해
    /// 등치면이 정확히 y=0 에 선다. 이 칸을 <see cref="FillCell"/>/<see cref="FillBox"/> 로 Full 로 채우면 등치면이 y=+0.083 으로 **솟아**
    /// 그 위 칸(y=0)이 PlacementGround 에서 Uneven 이 된다. 표면 칸을 채워야 하면 <see cref="SurfaceFill"/>/<see cref="SurfaceFillBox"/> 를 쓴다
    /// (자연 지층 밀도 규약값 — 깊은 칸은 Full 과 같고 y=-1 칸만 0.75). <see cref="Room"/>·<see cref="FlatFloor"/>·<see cref="StairUp"/> 의 바닥은 SurfaceFill 이다.
    /// </summary>
    public static class CellStage
    {
        const int N = WorldSettings.SamplesPerMeter;

        /// <summary>
        /// "사람이 서는" 칸 갱도의 기본 높이(칸 수). 옛 Carve2 / AimRig.Clear = 칸 + 위 칸. 설치물 판정이 머리 위 여유를 더 요구하게 되면
        /// 이 상수 한 곳만 바꾸면 <see cref="ClearColumn"/> 기본값을 쓰는 모든 무대가 따라간다.
        /// </summary>
        public const int DefaultClearance = 2;

        enum Mode
        {
            /// <summary>밀도 0, 재질 유지(밀도 0 표본의 재질은 안 쓰인다).</summary>
            Clear,
            /// <summary>밀도 Full + 재질.</summary>
            Full,
            /// <summary>자연 지층 밀도 규약값 + 재질 — <c>DensityScale.FromSignedDistance(표본 y)</c>. 지표층 함정을 피한다.</summary>
            Natural,
        }

        // ── 쓰기 ──

        /// <summary>칸 표본 전부를 공기로(밀도 0, 재질 유지). 옛 <c>SetBlock(c, Air)</c>. 바뀐 표본이 있으면 true. 맵 밖이면 false.</summary>
        public static bool ClearCell(VoxelWorld w, Vector3Int c) => Write(w, c, Vector3Int.one, Mode.Clear, BlockType.Air);

        /// <summary>
        /// 칸과 그 위로 height 칸을 비운다(옛 Carve2 / AimRig.Clear). 맵 밖 칸은 건너뛴다. 바뀐 게 있으면 true.
        /// </summary>
        public static bool ClearColumn(VoxelWorld w, Vector3Int c, int height = DefaultClearance) =>
            Write(w, c, new Vector3Int(1, height, 1), Mode.Clear, BlockType.Air);

        /// <summary>
        /// 칸 표본 전부를 꽉 채우고(밀도 Full) 재질을 mat 으로. 옛 <c>SetBlock(c, 고체)</c>. **y=-1 칸에 쓰면 표면이 +8cm 솟는다 — 위 지표층 함정 참고, SurfaceFill 을 써라.**
        /// 바뀐 표본이 있으면 true. 맵 밖이면 false.
        /// </summary>
        public static bool FillCell(VoxelWorld w, Vector3Int c, BlockType mat) => Write(w, c, Vector3Int.one, Mode.Full, mat);

        /// <summary>
        /// 칸을 자연 지층 밀도로 채우고 재질을 mat 으로. 깊은 칸(y ≤ -2)은 <see cref="FillCell"/> 과 비트까지 같고,
        /// 표면 칸(y = -1)은 윗 표본층이 0.75 로 남아 등치면이 y=0 그대로다(솟지 않는다).
        /// </summary>
        public static bool SurfaceFill(VoxelWorld w, Vector3Int c, BlockType mat) => Write(w, c, Vector3Int.one, Mode.Natural, mat);

        /// <summary>min 칸에서 size 칸 크기 상자를 비운다.</summary>
        public static void ClearBox(VoxelWorld w, Vector3Int min, Vector3Int size) => Write(w, min, size, Mode.Clear, BlockType.Air);

        /// <summary>상자를 Full 로 채운다(재질 mat). 표면 칸이 끼면 <see cref="SurfaceFillBox"/> 를 써라.</summary>
        public static void FillBox(VoxelWorld w, Vector3Int min, Vector3Int size, BlockType mat) => Write(w, min, size, Mode.Full, mat);

        /// <summary>상자를 자연 지층 밀도로 채운다(재질 mat) — <see cref="SurfaceFill"/> 의 상자판.</summary>
        public static void SurfaceFillBox(VoxelWorld w, Vector3Int min, Vector3Int size, BlockType mat) => Write(w, min, size, Mode.Natural, mat);

        /// <summary>상자 안 표본의 **재질만** 바꾼다(밀도는 그대로) — 균질한 재질에서 깎기·설치를 재려는 무대용.</summary>
        public static void FillMaterial(VoxelWorld w, Vector3Int min, Vector3Int size, BlockType mat)
        {
            if (!SampleBox(min, size, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)) return;
            var material = w.Field.Material;
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                material[DensityField.Index(i, j, k)] = (byte)mat;
            w.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        /// <summary>
        /// "방": size 칸 상자를 비우고, 그 발자국 바로 아래 한 층을 바닥(<paramref name="floor"/>)으로 채워 **정수 평면 바닥**을 보장한다
        /// (옛 <c>Carve + Solid(c+down)</c> 의 1:1 대체). 바닥은 <see cref="SurfaceFillBox"/> 라 y=-1 이 바닥이어도 표면이 솟지 않는다.
        /// 방 안 칸은 전부 PlacementGround 의 Ok 후보다.
        /// </summary>
        public static void Room(VoxelWorld w, Vector3Int min, Vector3Int size, BlockType floor = BlockType.WeakStone)
        {
            ClearBox(w, min, size);
            SurfaceFillBox(w, new Vector3Int(min.x, min.y - 1, min.z), new Vector3Int(size.x, 1, size.z), floor);
        }

        /// <summary>cell 바로 아래 칸을 바닥으로 채운다(옛 <c>Solid(c+down)</c>). cell 자체는 건드리지 않는다. 바뀐 게 있으면 true.</summary>
        public static bool FlatFloor(VoxelWorld w, Vector3Int cell, BlockType mat = BlockType.WeakStone) =>
            SurfaceFill(w, cell + Vector3Int.down, mat);

        /// <summary>
        /// 45° 계단: from 에서 시작해 dir 로 한 칸 갈 때마다 한 칸 오른다. 걷는 칸 steps+1 개(from 포함)를 각각 <see cref="ClearColumn"/> 으로 비우고
        /// (칸 + 위 칸 = 경사 레일의 <c>c+up</c> 요구) 각 칸 바로 아래를 바닥으로 채운다. **그 바닥이 곧 다음 칸의 디딤·경사 레일 출구의 지지**다
        /// (칸 c_i 의 출구 c_{i+1} 의 지지 칸 = c_i + dir). 걷는 칸 목록을 낮은 쪽부터 돌려준다.
        /// </summary>
        public static Vector3Int[] StairUp(VoxelWorld w, Vector3Int from, Facing dir, int steps, BlockType mat = BlockType.WeakStone,
                                           int clearance = DefaultClearance)
        {
            var cells = new Vector3Int[steps + 1];
            Vector3Int step = dir.Delta() + Vector3Int.up;
            for (int i = 0; i <= steps; i++) cells[i] = from + step * i;
            foreach (var c in cells) ClearColumn(w, c, clearance);   // 먼저 다 비우고
            foreach (var c in cells) FlatFloor(w, c, mat);             // 그 뒤 바닥 — 비움이 이웃 바닥을 지우지 못하게
            return cells;
        }

        // ── 읽기 (옛 GetBlock 의미 그대로) ──

        /// <summary>
        /// 칸의 대표 재질. 칸 표본 전부의 평균 밀도가 0.5 이상이면 고체이고 재질은 고체 표본 중 가장 많은 것(동률이면 광석·광맥 우선).
        /// 맵 밖은 Air. **옛 <c>VoxelWorld.GetBlock</c> 과 같은 값을 낸다**(호환 층이 살아 있는 동안 CellStageLegacyEquivalenceTests 가 맵 전체 262,144 칸에서 증명했다).
        /// </summary>
        public static BlockType TypeOf(VoxelWorld w, Vector3Int c)
        {
            if (!WorldSettings.InBounds(c.x, c.y, c.z)) return BlockType.Air;
            var field = w.Field;
            int i0 = c.x * N, j0 = (c.y - WorldSettings.MinY) * N, k0 = c.z * N;

            int sum = 0;
            for (int dk = 0; dk < N; dk++)
            for (int dj = 0; dj < N; dj++)
            for (int di = 0; di < N; di++)
                sum += field.Density[DensityField.Index(i0 + di, j0 + dj, k0 + dk)];

            const int cellSamples = N * N * N;
            if (sum < DensityScale.Iso * cellSamples) return BlockType.Air;

            int bestCount = 0;
            BlockType best = BlockType.Air;
            for (int dk = 0; dk < N; dk++)
            for (int dj = 0; dj < N; dj++)
            for (int di = 0; di < N; di++)
            {
                int n = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                if (field.Density[n] < DensityScale.Iso) continue;
                var m = (BlockType)field.Material[n];
                int count = 0;
                for (int ek = 0; ek < N; ek++)
                for (int ej = 0; ej < N; ej++)
                for (int ei = 0; ei < N; ei++)
                {
                    int n2 = DensityField.Index(i0 + ei, j0 + ej, k0 + ek);
                    if (field.Density[n2] >= DensityScale.Iso && field.Material[n2] == (byte)m) count++;
                }
                bool special = OreDistribution.IsOre(m) || VeinDistribution.IsVein(m);
                bool bestSpecial = OreDistribution.IsOre(best) || VeinDistribution.IsVein(best);
                if (count > bestCount || (count == bestCount && special && !bestSpecial))
                {
                    bestCount = count;
                    best = m;
                }
            }
            return best;
        }

        /// <summary>옛 <c>IsSolid(GetBlock(c))</c>.</summary>
        public static bool IsSolid(VoxelWorld w, Vector3Int c) => BlockDatabase.IsSolid(TypeOf(w, c));

        /// <summary>
        /// 칸 표본의 질량(밀도 합 x 표본 부피, m³) — 꽉 찬 칸 = 1. 맵 밖은 0. 깎임·편집 전후 "이 칸이 그대로인가" 를 정수 합으로 정확히 비교하는 용도
        /// (옛 <c>GetBlock(target)</c> 전후 비교의 대체).
        /// </summary>
        public static double CellMass(VoxelWorld w, Vector3Int c)
        {
            if (!WorldSettings.InBounds(c.x, c.y, c.z)) return 0.0;
            int i0 = c.x * N, j0 = (c.y - WorldSettings.MinY) * N, k0 = c.z * N;
            long sum = 0;
            for (int dk = 0; dk < N; dk++)
            for (int dj = 0; dj < N; dj++)
            for (int di = 0; di < N; di++)
                sum += w.Field.Density[DensityField.Index(i0 + di, j0 + dj, k0 + dk)];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        // ── 비평탄 변형 ("울퉁불퉁 → 설치 거부 → 평탄화 → 설치" 시나리오) ──
        // 아래 변형은 cell 이 이미 "방"(칸 안 공기 + 평평한 바닥)이라고 가정하고 발자국 열 하나/전부의 표본을 직접 쓴다.
        // 열 번호 column = dz*SamplesPerMeter + dx (dx,dz = 0..1, 칸 안 (x,z) 가 작은 쪽이 0).

        /// <summary>
        /// 바닥 한 열의 최상단 지지 표본(B0, 칸 바로 아래 윗층)을 0 으로 — 그 열 바닥이 0.5m 파인다. PlacementGround 는 **NoFloor** 로 읽는다.
        /// 칸이 맵 맨 아래(y = MinY)면 B0 가 맵 밖이라 false.
        /// </summary>
        public static bool Notch(VoxelWorld w, Vector3Int cell, int column)
        {
            if (!ColumnBase(cell, column, out int i, out int j0, out int k) || j0 - 1 < 0) return false;
            var d = w.Field.Density;
            int n = DensityField.Index(i, j0 - 1, k);
            if (d[n] == 0) return false;
            d[n] = 0;
            w.MarkDirtyRange(i, j0 - 1, k, i, j0 - 1, k);
            return true;
        }

        /// <summary>
        /// 한 열의 바닥 표면을 칸 바닥 평면(y) 위 <paramref name="heightM"/> 로 옮긴다(음수면 아래). 열의 네 표본(B1,B0,L0,L1)을
        /// <c>FromSignedDistance(표본 y - 표면 y)</c> 로 다시 써서 보간 등치면이 정확히 그 높이에 선다(|heightM| &lt; 0.75).
        /// 0.03 &lt; heightM &lt; 0.25 → **Uneven**, heightM ≥ 0.25 → L0 표본이 고체가 되어 **Buried**, heightM ≤ -0.25 → B0 가 공기가 되어 **NoFloor**.
        /// </summary>
        public static bool Bump(VoxelWorld w, Vector3Int cell, int column, float heightM = 0.5f)
        {
            if (!ColumnBase(cell, column, out int i, out int j0, out int k)) return false;
            return SetColumnSurface(w, i, j0, k, cell.y + heightM);
        }

        /// <summary>
        /// 바닥을 dir 방향으로 기울인다: 평면이 칸 중심 높이(y)를 지나고 dir 쪽으로 미터당 <paramref name="riseM"/> 오른다(riseM=1 이 45°).
        /// 발자국 열 중심은 칸 중심에서 ±0.25m 라 열 높이는 y ∓ 0.25·riseM 이다. 열마다 <see cref="Bump"/> 와 같은 SDF 표본을 쓴다(|riseM| ≤ 3).
        /// 0.12 &lt; |riseM| 이면 허용치(0.03) 밖이라 Uneven, |riseM| ≈ 1 부터는 낮은 쪽 B0·높은 쪽 L0 가 임계라 NoFloor/Buried 로 넘어간다.
        /// </summary>
        public static void Slope(VoxelWorld w, Vector3Int cell, Facing dir, float riseM)
        {
            Vector3Int d = dir.Delta();
            for (int column = 0; column < N * N; column++)
            {
                if (!ColumnBase(cell, column, out int i, out int j0, out int k)) continue;
                float ox = ((column % N) - 0.5f) * WorldSettings.SampleSize;   // 칸 중심에서 열 중심까지(±0.25)
                float oz = ((column / N) - 0.5f) * WorldSettings.SampleSize;
                SetColumnSurface(w, i, j0, k, cell.y + riseM * (d.x * ox + d.z * oz));
            }
        }

        /// <summary>
        /// 칸 바닥 위 첫 표본층(L0) 네 열을 밀도 <paramref name="density"/>(0~1)로. density &lt; 0.5 면 공기지만 표면이 평면 위로 솟은 **Uneven**
        /// (0.1 이하는 허용치 안이라 Ok), density ≥ 0.5 면 L0 가 고체라 **Buried**.
        /// </summary>
        public static void HalfFill(VoxelWorld w, Vector3Int cell, float density)
        {
            ushort value = DensityScale.FromFloat(density);
            bool any = false;
            for (int column = 0; column < N * N; column++)
            {
                if (!ColumnBase(cell, column, out int i, out int j0, out int k)) continue;
                w.Field.Density[DensityField.Index(i, j0, k)] = value;
                any = true;
            }
            if (!any) return;
            PlacementGround.Base(cell, out int bi, out int bj, out int bk);
            w.MarkDirtyRange(bi, bj, bk, bi + N - 1, bj, bk + N - 1);
        }

        // ── 독립 오라클 ──

        /// <summary>
        /// 칸 발자국 열 4개(번호는 위 규약)의 **바닥 높이**(m, 월드 y) — production 의 PlacementGround 를 쓰지 않고
        /// <see cref="DensityField.Sample"/> (메쉬 표면과 같은 삼선형 보간 밀도)을 열 중심에서 칸 위 경계(y+1)부터 아래(y-1)로 훑어 처음 0.5 를 넘는
        /// 곳을 이분법으로 좁힌다. 열 중심은 표본 중심이라 수평 보간이 사라지고 수직 선형 보간만 남는다.
        /// 칸 위 경계가 이미 고체면 그 높이(y+1), y-1 까지 고체가 없으면 NaN.
        /// </summary>
        public static float[] FloorHeights(VoxelWorld w, Vector3Int cell)
        {
            var heights = new float[N * N];
            for (int column = 0; column < heights.Length; column++)
            {
                float x = cell.x + ((column % N) + 0.5f) * WorldSettings.SampleSize;
                float z = cell.z + ((column / N) + 0.5f) * WorldSettings.SampleSize;
                heights[column] = SurfaceBelow(w.Field, x, z, cell.y + 1f, cell.y - 1f);
            }
            return heights;
        }

        static float SurfaceBelow(DensityField field, float x, float z, float top, float bottom)
        {
            if (field.Sample(new Vector3(x, top, z)) >= 0.5f) return top;

            const int steps = 40;   // 0.05m 간격
            float hi = top;
            for (int s = 1; s <= steps; s++)
            {
                float y = top - (top - bottom) * s / steps;
                if (field.Sample(new Vector3(x, y, z)) >= 0.5f)
                {
                    float lo = y;   // 고체
                    for (int b = 0; b < 40; b++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        if (field.Sample(new Vector3(x, mid, z)) >= 0.5f) lo = mid; else hi = mid;
                    }
                    return (lo + hi) * 0.5f;
                }
                hi = y;
            }
            return float.NaN;
        }

        // ── 내부 ──

        /// <summary>정수 칸 상자를 표본 범위(양 끝 포함)로. 맵에 걸친 부분만(없으면 false) — 옛 SetBlock 의 InBounds 규약을 상자로 확장한 것.</summary>
        static bool SampleBox(Vector3Int min, Vector3Int size, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)
        {
            i0 = Mathf.Max(0, min.x * N);
            j0 = Mathf.Max(0, (min.y - WorldSettings.MinY) * N);
            k0 = Mathf.Max(0, min.z * N);
            i1 = Mathf.Min(DensityField.SX - 1, (min.x + size.x) * N - 1);
            j1 = Mathf.Min(DensityField.SY - 1, (min.y + size.y - WorldSettings.MinY) * N - 1);
            k1 = Mathf.Min(DensityField.SZ - 1, (min.z + size.z) * N - 1);
            return size.x > 0 && size.y > 0 && size.z > 0 && i0 <= i1 && j0 <= j1 && k0 <= k1;
        }

        static bool Write(VoxelWorld w, Vector3Int min, Vector3Int size, Mode mode, BlockType mat)
        {
            if (!SampleBox(min, size, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)) return false;
            var density = w.Field.Density;
            var material = w.Field.Material;
            bool changed = false;
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            {
                ushort d = mode == Mode.Clear ? (ushort)0
                         : mode == Mode.Full ? (ushort)DensityScale.Full
                         : DensityScale.FromSignedDistance(WorldSettings.SampleCenterY(j));
                for (int i = i0; i <= i1; i++)
                {
                    int n = DensityField.Index(i, j, k);
                    if (density[n] != d) { density[n] = d; changed = true; }
                    if (mode != Mode.Clear && material[n] != (byte)mat) { material[n] = (byte)mat; changed = true; }
                }
            }
            if (changed) w.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            return changed;
        }

        /// <summary>열 번호 → 그 열의 표본 (i, L0 층 인덱스 j0, k). 맵 밖 칸이면 false.</summary>
        static bool ColumnBase(Vector3Int cell, int column, out int i, out int j0, out int k)
        {
            i = j0 = k = 0;
            if (column < 0 || column >= N * N || !WorldSettings.InBounds(cell.x, cell.y, cell.z)) return false;
            i = cell.x * N + column % N;
            j0 = (cell.y - WorldSettings.MinY) * N;
            k = cell.z * N + column / N;
            return true;
        }

        /// <summary>열 (i,k) 의 B1,B0,L0,L1 네 표본(j0-2..j0+1)을 표면 높이 surfaceY 에 맞는 SDF 밀도로 쓴다. 범위를 벗어난 층은 건너뛴다.</summary>
        static bool SetColumnSurface(VoxelWorld w, int i, int j0, int k, float surfaceY)
        {
            bool changed = false;
            for (int j = j0 - 2; j <= j0 + 1; j++)
            {
                if (j < 0 || j >= DensityField.SY) continue;
                ushort d = DensityScale.FromSignedDistance(WorldSettings.SampleCenterY(j) - surfaceY);
                int n = DensityField.Index(i, j, k);
                if (w.Field.Density[n] == d) continue;
                w.Field.Density[n] = d;
                changed = true;
            }
            if (changed) w.MarkDirtyRange(i, Mathf.Max(0, j0 - 2), k, i, Mathf.Min(DensityField.SY - 1, j0 + 1), k);
            return changed;
        }
    }
}
