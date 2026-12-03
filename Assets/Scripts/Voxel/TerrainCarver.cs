using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>한 번의 깎기(틱) 결과. 재사용하려고 <see cref="Clear"/> 가 있다.</summary>
    public sealed class CarveResult
    {
        /// <summary>실제로 줄어든 밀도 x 표본 부피 (m³). 광석 개수·성능 측정의 기준이다.</summary>
        public float RemovedVolume;

        /// <summary>재질별로 깎아낸 부피 (m³). 인덱스 = (int)BlockType.</summary>
        public readonly float[] VolumeByMaterial = new float[256];

        /// <summary>밀도가 바뀐 표본 수.</summary>
        public int ChangedSamples;

        /// <summary>구 안에서 아직 깎을 수 있었던 표본 수 (남은 밀도가 구 모양 바닥보다 크고, 티어·가득참 조건 통과).</summary>
        public int CarvableSamples;

        /// <summary>구 안에서 깎을 수 없어 남겨 둔 고체 표본 수 (티어 부족 · 광맥 · 바닥 · 인벤 가득).</summary>
        public int SkippedSolidSamples;

        /// <summary>
        /// 구 안에서 **보호**(설치물이 선 칸 · 그 아래 지지 바닥, <see cref="IProtectionSource"/>) 때문에 건드리지 않은 고체 표본 수.
        /// 못 깎는 재질(<see cref="SkippedSolidSamples"/>)과 따로 센다 — 원인이 다르다. 장부(RemovedVolume 등)에는 이 표본이 안 들어간다.
        /// </summary>
        public int ProtectedSamples;

        /// <summary>구 안 깎을 수 있는 질량의 가중 합(Σ w·남은 깎을 양) — 깎기 전 / 후. 진행 표시용.</summary>
        public float MassBefore, MassAfter;

        /// <summary>쓴 작업량 (경도·m³ 단위). 캡으로 줄었거나 구가 다 파여 남은 작업은 버려진다.</summary>
        public float WorkSpent;

        public void Clear()
        {
            RemovedVolume = 0f;
            System.Array.Clear(VolumeByMaterial, 0, VolumeByMaterial.Length);
            ChangedSamples = 0;
            CarvableSamples = 0;
            SkippedSolidSamples = 0;
            ProtectedSamples = 0;
            MassBefore = MassAfter = 0f;
            WorkSpent = 0f;
        }
    }

    /// <summary>
    /// 구 모양으로 밀도를 줄이는 깎기. 곡괭이·드릴이 지형을 "깎는" 경로다 (바닥을 다듬는 평탄화는 <see cref="TerrainFlattener"/>).
    ///
    /// **모양: 정확한 구.** 표본마다 "구가 깎을 수 있는 가장 낮은 밀도(바닥)" 가 있다 — 중심까지 거리 d 에서
    /// 바닥 = clamp(0.5 − (r − d), 0, 1) (밀도 장의 규약 "표면에서 0.5, 미터당 1" 과 같은 기울기). 표본은 이 바닥까지만 내려가고
    /// 그 이하로는 안 내려간다. 모든 표본이 바닥에 닿으면 밀도 0.5 를 지나는 면이 **중심에서 정확히 r 만큼 떨어진 구면**이다 —
    /// 표본 격자와 구 중심의 어긋남(표본 간격 0.5m 에 반지름 0.8m 면 몇 개 안 된다)과 무관하게 같은 둥근 굴이 나온다.
    /// 그래서 범위 표시(반지름 r 의 고리)가 실제로 파이는 모양과 같다.
    ///
    /// **작업량 모델.** 곡괭이가 틱마다 쓰는 작업량 W = (속도 배율 x dt) 를 깎을 수 있는 표본에 가중치 w 로 나눠 준다.
    /// 표본 i 가 받는 작업은 W·w_i/Σw, 이걸 그 표본의 경도 H_i 와 표본 부피 V 로 나눈 만큼 밀도가 줄어든다:
    ///     Δρ_i = W·w_i / (Σw · V · H_i)
    /// 그러면 깎여 나가는 부피는 구의 크기·모양과 상관없이 (배율/H) m³/s 다 — 옛 규칙("나무 곡괭이로 H 초에 1m³") 그대로라
    /// 광석 1개/m³ 와 합쳐도 경제(SPEC 3·11장)가 안 바뀐다. 단단한 재질이 섞여 있으면 그만큼 느려진다(경도 가중).
    /// 가중치 w = 1 − (d/(r+0.5))² (중심 1 → 구 바깥 0.5m 에서 0). 표본이 바닥에 닿으면(더 줄일 수 없으면) 그 표본의 몫은
    /// 아직 더 줄일 수 있는 표본들에 다시 나뉜다 — 끝까지 정확하다. 이미 빈 표본과 깎을 수 없는 표본은 나눔에서 빠지므로
    /// 한쪽이 비었거나 암반에 닿아도 남은 고체가 같은 속도로 깎인다. 그래서 중심 쪽이 먼저 비고 구멍이 바깥으로 자란다.
    ///
    /// **깎을 수 없는 재질**(티어 부족한 암반층 · 바닥 암반 · 광맥 · 인벤이 가득 찬 광석)은 구 안에 있어도 밀도를 건드리지 않는다 —
    /// 그래서 암반층 경계는 구가 걸쳐도 평평하게 남고 광맥은 덩어리째 튀어나온다.
    ///
    /// **굴착 보호 (B-2).** <c>protection</c> 을 주면 설치물이 선 1m 칸과 그 바로 아래 지지 칸의 표본은 구 안에 있어도 건드리지 않는다
    /// (못 깎는 재질과 같은 방식으로 남기되 <see cref="CarveResult.ProtectedSamples"/> 로 따로 센다). 구가 걸치는 칸 상자를 칸마다 **한 번만** 묻는다
    /// (표본마다 묻지 않는다). 보호가 없으면(null) 이 경로는 아예 안 돈다 — 기존 호출의 결과는 비트까지 같다.
    /// </summary>
    public sealed class TerrainCarver
    {
        // 재사용 버퍼 (구 안 표본은 반지름 1.6m 에서도 수백 개).
        int[] sampleIndex = new int[1024];
        float[] weight = new float[1024];
        float[] hardness = new float[1024];
        int[] density = new int[1024];
        int[] removable = new int[1024];     // 구 바닥까지 더 줄일 수 있는 밀도 (정수 단위)
        float[] applied = new float[1024];   // 밀도 단위(0~1)로 줄일 양
        bool[] active = new bool[1024];
        byte[] material = new byte[1024];

        // 보호 지역 마스크: 구가 걸치는 1m 칸 상자 하나(드릴 지지 반지름 2.1m 면 축마다 최대 6칸) — 0 = 아직 안 물음, 1 = 보호 아님, 2 = 보호.
        byte[] protectionState = new byte[6 * 6 * 6];
        IProtectionSource protectionSource;
        int maskCellX0, maskCellY0, maskCellZ0, maskCountX, maskCountY;

        /// <summary>밀도 기울기의 반폭(m). 표면 ±0.5m 에서 0/1 로 포화한다 (<see cref="DensityScale.FromSignedDistance"/>).</summary>
        public const float EdgeWidth = 0.5f;

        /// <summary>구 가중치 (중심 1, 지지 반지름 가장자리 0). 테스트가 같은 식을 쓴다.</summary>
        public static float Weight(float distanceSqr, float supportSqr) => 1f - distanceSqr / supportSqr;

        /// <param name="work">이번 틱의 작업량 = 속도 배율 x dt (경도 단위: 나무 곡괭이 기준 "경도 초").</param>
        /// <param name="blocked">재질별 깎기 금지 (인벤이 가득 찬 광석 등). null 이면 없음. 인덱스 = (int)BlockType.</param>
        /// <param name="volumeCap">재질별 이번 틱 최대 부피 (m³). null 이면 제한 없음 — 인벤 자리가 모자란 광석을 막는 데 쓴다.</param>
        /// <param name="protection">null 이 아니면 보호 칸(설치물이 선 칸 · 그 아래 지지 칸)의 표본은 깎지 않는다. 결과는 <see cref="CarveResult.ProtectedSamples"/> 로 센다.</param>
        public void Carve(VoxelWorld world, Vector3 center, float radius, float work, PickaxeTier tier,
                          bool[] blocked, float[] volumeCap, CarveResult result, IProtectionSource protection = null)
        {
            result.Clear();
            if (world == null || radius <= 0f || work <= 0f) return;

            DensityField field = world.Field;
            float support = radius + EdgeWidth;
            float s2 = support * support;
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(center.x - support));
            int i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(center.x + support));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(center.y - support));
            int j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(center.y + support));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(center.z - support));
            int k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(center.z + support));

            if (protection != null) BeginProtection(protection, i0, j0, k0, i1, j1, k1);

            int count = 0;
            for (int k = k0; k <= k1; k++)
            {
                float dz = WorldSettings.SampleCenter(k) - center.z;
                for (int j = j0; j <= j1; j++)
                {
                    float dy = WorldSettings.SampleCenterY(j) - center.y;
                    int depth = TerrainGenerator.DepthOfLayer(j);
                    for (int i = i0; i <= i1; i++)
                    {
                        float dx = WorldSettings.SampleCenter(i) - center.x;
                        float d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 >= s2) continue;

                        int n = DensityField.Index(i, j, k);
                        int d = field.Density[n];
                        if (d == 0) continue;

                        // 이 표본이 구 때문에 내려갈 수 있는 가장 낮은 밀도. 이미 그 이하면 할 일이 없다.
                        int floor = DensityScale.FromSignedDistance(radius - Mathf.Sqrt(d2));
                        if (d <= floor) continue;

                        // 보호 칸의 표본은 재질·티어와 상관없이 그대로 둔다 (장부·작업량 나눔에도 안 들어간다).
                        if (protection != null && IsProtectedSample(i, j, k))
                        {
                            if (d >= DensityScale.Iso) result.ProtectedSamples++;
                            continue;
                        }

                        var mat = (BlockType)field.Material[n];
                        bool carvable = BlockDatabase.CanBreak(mat, tier) && (blocked == null || !blocked[(int)mat]);
                        if (!carvable)
                        {
                            if (d >= DensityScale.Iso) result.SkippedSolidSamples++;
                            continue;
                        }

                        if (count == sampleIndex.Length) Grow();
                        sampleIndex[count] = n;
                        weight[count] = Weight(d2, s2);
                        hardness[count] = BlockDatabase.Hardness(mat, depth);
                        density[count] = d;
                        removable[count] = d - floor;
                        material[count] = (byte)mat;
                        applied[count] = 0f;
                        active[count] = true;
                        count++;
                    }
                }
            }

            result.CarvableSamples = count;
            for (int s = 0; s < count; s++) result.MassBefore += weight[s] * removable[s] * DensityScale.Inverse;
            if (count == 0) return;

            // 작업량을 가중치대로 나누고, 바닥에 닿은 표본이 있으면 남은 작업을 나머지에 다시 나눈다. 한 라운드마다 적어도 한 표본이
            // 바닥에 닿거나 끝나므로 (표본 수 + 1) 라운드 안에 정확히 끝난다.
            float remaining = work;
            int activeCount = count;
            for (int round = 0; round <= count && remaining > 1e-9f && activeCount > 0; round++)
            {
                float sumW = 0f;
                for (int s = 0; s < count; s++) if (active[s]) sumW += weight[s];
                if (sumW <= 0f) break;

                bool saturated = false;
                float used = 0f;
                for (int s = 0; s < count; s++)
                {
                    if (!active[s]) continue;
                    float want = remaining * weight[s] / (sumW * WorldSettings.SampleVolume * hardness[s]);
                    float room = removable[s] * DensityScale.Inverse - applied[s];
                    if (want >= room)
                    {
                        want = room;
                        active[s] = false;
                        activeCount--;
                        saturated = true;
                    }
                    applied[s] += want;
                    used += want * WorldSettings.SampleVolume * hardness[s];
                }
                remaining -= used;
                if (!saturated) break;
            }

            // 재질별 부피 상한 (인벤 자리). 넘치면 그 재질 표본의 줄임을 비례해서 줄인다.
            if (volumeCap != null)
            {
                for (int m = 0; m < 256; m++)
                {
                    float cap = volumeCap[m];
                    if (float.IsPositiveInfinity(cap)) continue;

                    float planned = 0f;
                    for (int s = 0; s < count; s++)
                        if (material[s] == m) planned += applied[s] * WorldSettings.SampleVolume;
                    if (planned <= cap || planned <= 0f) continue;

                    float scale = Mathf.Max(0f, cap) / planned;
                    for (int s = 0; s < count; s++)
                        if (material[s] == m) applied[s] *= scale;
                }
            }

            // 적용. 밀도는 정수라 줄임을 반올림한다 (한 틱 줄임 최소치가 수십 단위라 오차가 1~2% 이하).
            int ci0 = int.MaxValue, cj0 = int.MaxValue, ck0 = int.MaxValue;
            int ci1 = int.MinValue, cj1 = int.MinValue, ck1 = int.MinValue;
            float spent = 0f;
            for (int s = 0; s < count; s++)
            {
                int dec = Mathf.RoundToInt(applied[s] * DensityScale.Full);
                if (dec <= 0) continue;
                if (dec > removable[s]) dec = removable[s];

                int n = sampleIndex[s];
                field.Density[n] = (ushort)(density[s] - dec);
                removable[s] -= dec;

                float volume = dec * DensityScale.Inverse * WorldSettings.SampleVolume;
                result.VolumeByMaterial[material[s]] += volume;
                result.RemovedVolume += volume;
                spent += volume * hardness[s];
                result.ChangedSamples++;

                int j = n / (DensityField.SX * DensityField.SZ);
                int k = (n / DensityField.SX) % DensityField.SZ;
                int i = n % DensityField.SX;
                if (i < ci0) ci0 = i; if (i > ci1) ci1 = i;
                if (j < cj0) cj0 = j; if (j > cj1) cj1 = j;
                if (k < ck0) ck0 = k; if (k > ck1) ck1 = k;
            }
            result.WorkSpent = spent;

            for (int s = 0; s < count; s++) result.MassAfter += weight[s] * removable[s] * DensityScale.Inverse;
            if (result.ChangedSamples > 0) world.MarkDirtyRange(ci0, cj0, ck0, ci1, cj1, ck1);
        }

        // ── 굴착 보호 ──

        /// <summary>구가 걸치는 표본 범위의 1m 칸 상자로 마스크를 준비한다 (칸 상자 하나 = 최대 6x6x6 이라 거의 할당 없이 재사용).</summary>
        void BeginProtection(IProtectionSource protection, int i0, int j0, int k0, int i1, int j1, int k1)
        {
            protectionSource = protection;
            int spm = WorldSettings.SamplesPerMeter;
            maskCellX0 = i0 / spm;
            maskCellY0 = j0 / spm;
            maskCellZ0 = k0 / spm;
            maskCountX = Mathf.Max(0, i1 / spm - maskCellX0 + 1);
            maskCountY = Mathf.Max(0, j1 / spm - maskCellY0 + 1);
            int countZ = Mathf.Max(0, k1 / spm - maskCellZ0 + 1);

            int cells = maskCountX * maskCountY * countZ;
            if (protectionState.Length < cells) protectionState = new byte[cells];
            else System.Array.Clear(protectionState, 0, cells);
        }

        /// <summary>표본 (i,j,k)(맵 안)가 속한 칸이 보호 칸인가. 칸마다 처음 한 번만 <see cref="IProtectionSource"/> 에 묻고 결과를 마스크에 둔다.</summary>
        bool IsProtectedSample(int i, int j, int k)
        {
            int spm = WorldSettings.SamplesPerMeter;
            int cx = i / spm, cy = j / spm, cz = k / spm;
            int m = ((cz - maskCellZ0) * maskCountY + (cy - maskCellY0)) * maskCountX + (cx - maskCellX0);
            byte state = protectionState[m];
            if (state == 0)
            {
                state = (byte)(protectionSource.IsCellProtected(new Vector3Int(cx, WorldSettings.MinY + cy, cz)) ? 2 : 1);
                protectionState[m] = state;
            }
            return state == 2;
        }

        /// <summary>표본 (i,j,k) 가 속한 1m 칸 — 칸 하나가 표본 2x2x2 를 품는다 (<see cref="PlacementGround.Base"/> 의 역). 맵 밖 표본(음수 인덱스)도 내림으로 돌려준다.</summary>
        public static Vector3Int CellOfSample(int i, int j, int k) => new Vector3Int(
            WorldSettings.FloorDiv(i, WorldSettings.SamplesPerMeter),
            WorldSettings.MinY + WorldSettings.FloorDiv(j, WorldSettings.SamplesPerMeter),
            WorldSettings.FloorDiv(k, WorldSettings.SamplesPerMeter));

        /// <summary>
        /// 점 p 를 둘러싼 8개 표본 중 고체인 것 가운데 가장 가까운 표본의 인덱스 (고체가 없으면 false).
        /// <see cref="DensityField.MaterialNear"/> 가 재질을 고르는 것과 **같은 선택**이다 — 굴착 관문(재질)과 보호 관문(칸)이 같은 표본을 본다.
        /// 맵 밖 표본(인덱스가 범위 밖)도 나올 수 있다 (맵 옆·아래는 고체).
        /// </summary>
        public static bool TryNearestSolidSample(DensityField field, Vector3 p, out int si, out int sj, out int sk)
        {
            float u = p.x / WorldSettings.SampleSize - 0.5f;
            float v = (p.y - WorldSettings.MinY) / WorldSettings.SampleSize - 0.5f;
            float w = p.z / WorldSettings.SampleSize - 0.5f;
            int i0 = Mathf.FloorToInt(u), j0 = Mathf.FloorToInt(v), k0 = Mathf.FloorToInt(w);

            float best = float.MaxValue;
            bool found = false;
            si = sj = sk = 0;
            for (int dk = 0; dk <= 1; dk++)
            for (int dj = 0; dj <= 1; dj++)
            for (int di = 0; di <= 1; di++)
            {
                int i = i0 + di, j = j0 + dj, k = k0 + dk;
                if (field.DensityAt(i, j, k) < DensityScale.Iso) continue;
                float ex = u - i, ey = v - j, ez = w - k;
                float d = ex * ex + ey * ey + ez * ez;
                if (d >= best) continue;
                best = d;
                si = i; sj = j; sk = k;
                found = true;
            }
            return found;
        }

        void Grow()
        {
            int size = sampleIndex.Length * 2;
            System.Array.Resize(ref sampleIndex, size);
            System.Array.Resize(ref weight, size);
            System.Array.Resize(ref hardness, size);
            System.Array.Resize(ref density, size);
            System.Array.Resize(ref removable, size);
            System.Array.Resize(ref applied, size);
            System.Array.Resize(ref active, size);
            System.Array.Resize(ref material, size);
        }
    }
}
