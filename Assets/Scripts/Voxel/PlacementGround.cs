using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// **지지 판정 — 설치물 12종이 전부 같은 함수 하나를 쓴다** ("그 칸 바닥이 평평하고 단단한가", B-2).
    ///
    /// 설치물은 1m 정수 칸(Vector3Int, 칸 (x,y,z) = [x,x+1]×[y,y+1]×[z,z+1])에 놓인다. 지형은 0.5m 간격 밀도 표본이라
    /// 칸 하나가 표본 열 2×2 개를 품는다. 이 클래스는 **그 칸의 발자국 표본 열만** 읽는다 — 이웃 칸 표본은 안 본다
    /// (계단처럼 이웃 높이가 달라도 이 칸 자체가 평평하면 통과해야 하고, 굴착 보호가 지킬 표본 집합과 같아야 하기 때문이다):
    ///
    /// <code>
    ///   열 하나(i,k)에서 위에서 아래로:  L1 = y+0.75   칸 안 위층
    ///                                   L0 = y+0.25   칸 안 아래층
    ///                                   ─────── 칸 바닥 평면 y ───────
    ///                                   B0 = y-0.25   지지 칸 윗층
    ///                                   B1 = y-0.75   지지 칸 아랫층
    /// </code>
    ///
    ///  - **비었다(Clear)** : 칸 안 표본 8개(L0,L1 × 열 4)가 전부 공기(밀도 &lt; Iso). 평균이 아니라 표본별이다.
    ///  - **단단하다(Solid)**: 지지 칸 표본 8개(B0,B1 × 열 4)가 전부 고체(밀도 ≥ Iso) — 얇은 판 위에는 못 놓는다. 재질은 안 본다(광석·광맥도 바닥이 된다).
    ///  - **평평하다(Flat)**: 열마다 등치면(밀도 0.5)이 B0·L0 사이를 지나는 높이를 구해 칸 바닥 평면(y)과의 차가 <see cref="FlatTolerance"/> 이내.
    ///    (B0, L0) = (0.75, 0.25)·(1.0, 0.0)·(0.8, 0.2) 처럼 합이 1 이면 등치면이 정확히 y 다 — 평탄화 도구가 쓰는 모양, 자연 윗면(y=0), 이진 스테이징이 다 이 모양이다.
    ///
    /// 맵 밖(위쪽 y ≥ 0 의 공기, 옆·아래 고체)은 <see cref="DensityField.DensityAt"/> 가 규칙대로 돌려준다 — 광산 윗면(y=0) 칸이 그대로 통과한다.
    /// **광산 발자국(x,z ∈ [0,64)) 밖의 칸에는 부르지 마라**: 거기는 지상 프리미티브라 SurfaceWorld 가 맡는다. 밖이면 <see cref="Verdict.OutOfMine"/>.
    ///
    /// 설치 판정(<see cref="Evaluate"/>)은 엄격하고(평평해야 한다), 지지 소실 스윕은 느슨하다(<see cref="SweepVerdict"/> — 평평함은 안 본다):
    /// 이웃 굴착·세이브 양자화로 설치된 라인이 한꺼번에 회수되는 일을 막으려는 것이다. 굴착 보호는 <see cref="OwnedSamples"/>
    /// (칸 + 그 아래 지지 칸 = 이 클래스가 읽는 표본 전부)를 지킨다 — 판정 표본과 보호 표본은 늘 같다.
    /// </summary>
    public static class PlacementGround
    {
        /// <summary>
        /// 칸 바닥 평면과의 높이 차 허용치 (m). 평탄화·이진 스테이징·자연 윗면 출력은 정확히 0 이고, 수레 덱(0.08)에서 접촉 여유(0.02)를
        /// 뺀 0.06m 안쪽이어야 수레가 안 걸리므로 그 절반 아래로 잡았다. 이 값을 바꾸면 옛 세이브의 설치물이 판정을 못 넘을 수 있다 — 세이브 버전 판단.
        /// </summary>
        public const float FlatTolerance = 0.03f;

        public enum Verdict
        {
            /// <summary>놓을 수 있다.</summary>
            Ok,
            /// <summary>칸 안에 지형이 있다(표본 중 하나라도 고체) — 칸이 비어 있지 않다.</summary>
            Buried,
            /// <summary>칸은 비었지만 지지 칸이 단단하지 않다(비었거나 얇다).</summary>
            NoFloor,
            /// <summary>바닥은 단단하지만 평평하지 않다(칸 바닥 평면에서 <see cref="FlatTolerance"/> 넘게 어긋난 열이 있다).</summary>
            Uneven,
            /// <summary>광산 발자국 밖 칸 — 이 클래스가 판정할 곳이 아니다.</summary>
            OutOfMine,
        }

        // 거부 사유 문구. Buried/NoFloor 는 B-1 까지의 문구 그대로다(테스트·안내가 이미 쓴다).
        public const string BuriedReason = "블록 안에는 놓을 수 없다";
        public const string NoFloorReason = "바닥이 필요하다 (고체 블록 위에만)";
        public const string UnevenReason = "바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)";
        public const string OutOfMineReason = "여기엔 놓을 수 없다";

        public static string ReasonOf(Verdict verdict)
        {
            switch (verdict)
            {
                case Verdict.Buried: return BuriedReason;
                case Verdict.NoFloor: return NoFloorReason;
                case Verdict.Uneven: return UnevenReason;
                case Verdict.OutOfMine: return OutOfMineReason;
                default: return null;
            }
        }

        /// <summary>표본 인덱스 기준점: 칸의 첫 열(i0,k0) 과 칸 아래층 표본 j0(= y+0.25 층).</summary>
        public static void Base(Vector3Int cell, out int i0, out int j0, out int k0)
        {
            i0 = cell.x * WorldSettings.SamplesPerMeter;
            j0 = (cell.y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter;
            k0 = cell.z * WorldSettings.SamplesPerMeter;
        }

        /// <summary>이 칸의 지지·점유 표본 범위(양 끝 포함): 칸 + 바로 아래 지지 칸 = 열 2×2 × 층 4. 굴착 보호·평탄화 충돌 검사가 쓴다.</summary>
        public static void OwnedSamples(Vector3Int cell, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)
        {
            Base(cell, out i0, out j0, out k0);
            i1 = i0 + WorldSettings.SamplesPerMeter - 1;
            k1 = k0 + WorldSettings.SamplesPerMeter - 1;
            j1 = j0 + WorldSettings.SamplesPerMeter - 1;
            j0 -= WorldSettings.SamplesPerMeter;   // 아래 지지 칸까지
        }

        public static bool InMine(Vector3Int cell) =>
            cell.x >= 0 && cell.x < WorldSettings.SizeX && cell.z >= 0 && cell.z < WorldSettings.SizeZ;

        // ── 엄격한 판정 (설치) ──

        /// <summary>
        /// 이 칸에 설치물을 놓을 수 있는가. 순서는 사유 우선순위다: 칸 안이 막혔으면 Buried → 지지가 안 단단하면 NoFloor → 평평하지 않으면 Uneven.
        /// <paramref name="worstDeviation"/> 은 열 중 바닥 평면에서 가장 크게 어긋난 높이 차(m, 절댓값) — Uneven 일 때 안내·테스트용. 바닥을 못 읽으면 0.
        /// </summary>
        public static Verdict Evaluate(DensityField field, Vector3Int cell, out float worstDeviation)
        {
            worstDeviation = 0f;
            if (!InMine(cell)) return Verdict.OutOfMine;

            Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;

            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            for (int dj = 0; dj < n; dj++)
                if (field.DensityAt(i0 + di, j0 + dj, k0 + dk) >= DensityScale.Iso) return Verdict.Buried;

            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
                if (field.DensityAt(i0 + di, j0 - 1, k0 + dk) < DensityScale.Iso
                    || field.DensityAt(i0 + di, j0 - 2, k0 + dk) < DensityScale.Iso) return Verdict.NoFloor;

            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            {
                float dev = Mathf.Abs(ColumnFloorDeviation(field, i0 + di, j0, k0 + dk));
                if (dev > worstDeviation) worstDeviation = dev;
            }
            return worstDeviation > FlatTolerance ? Verdict.Uneven : Verdict.Ok;
        }

        public static Verdict Evaluate(DensityField field, Vector3Int cell) => Evaluate(field, cell, out _);

        public static bool CanPlace(DensityField field, Vector3Int cell) => Evaluate(field, cell) == Verdict.Ok;

        /// <summary>
        /// 열 (i,k) 의 바닥 높이가 칸 바닥 평면(y)에서 얼마나 어긋나는가 (m, 부호 있음 — 양수 = 평면보다 높다).
        /// 칸 아래층(B0 = y-0.25)이 고체이고 칸 위층(L0 = y+0.25)이 공기일 때 두 표본 사이를 선형 보간해 밀도 0.5 를 지나는 높이를 구한다.
        /// 그 조건이 아니면(막혔거나 비었으면) 0 을 돌려준다 — 호출한 쪽이 Buried/NoFloor 를 먼저 거른다.
        /// </summary>
        public static float ColumnFloorDeviation(DensityField field, int i, int j0, int k)
        {
            int dB0 = field.DensityAt(i, j0 - 1, k);
            int dL0 = field.DensityAt(i, j0, k);
            if (dB0 < DensityScale.Iso || dL0 >= DensityScale.Iso) return 0f;
            float t = (dB0 - DensityScale.Iso) / (float)(dB0 - dL0);   // B0 중심에서 L0 중심까지 0.5m 중 표면까지의 비율
            return -WorldSettings.SampleSize * 0.5f + WorldSettings.SampleSize * t;
        }

        // ── 느슨한 판정 (지지 소실 스윕) ──

        /// <summary>
        /// 이미 설치된 것을 회수해야 하는가를 묻는 느슨한 판정: 지지 칸 윗층(B0) 열 4개가 전부 고체이고(받치는 게 남아 있다) 칸이 묻히지 않았다
        /// (칸 안 표본 8개 중 고체가 절반 미만). 평평함은 안 본다 — 이웃 굴착의 둥근 모서리나 세이브 양자화로 라인이 통째로 사라지면 안 된다.
        /// </summary>
        public static bool SweepOk(DensityField field, Vector3Int cell)
        {
            if (!InMine(cell)) return true;   // 발자국 밖은 이 판정의 몫이 아니다
            Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;

            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
                if (field.DensityAt(i0 + di, j0 - 1, k0 + dk) < DensityScale.Iso) return false;

            int solid = 0;
            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            for (int dj = 0; dj < n; dj++)
                if (field.DensityAt(i0 + di, j0 + dj, k0 + dk) >= DensityScale.Iso) solid++;
            return solid * 2 < n * n * n;
        }

        // ── 읽기 도우미 ──

        /// <summary>칸 안 표본 8개가 전부 공기인가 (Evaluate 의 첫 단계만).</summary>
        public static bool IsClear(DensityField field, Vector3Int cell)
        {
            Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;
            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
            for (int dj = 0; dj < n; dj++)
                if (field.DensityAt(i0 + di, j0 + dj, k0 + dk) >= DensityScale.Iso) return false;
            return true;
        }

        /// <summary>
        /// 지지 칸(바로 아래 칸)의 윗층 표본 4개 중 재질이 <paramref name="material"/> 인 개수. 추출기가 광맥 위에 앉았는지 보는 등 재질이 필요한 곳이 쓴다.
        /// </summary>
        public static int CountSupportMaterial(DensityField field, Vector3Int cell, BlockType material)
        {
            Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;
            int count = 0;
            for (int dk = 0; dk < n; dk++)
            for (int di = 0; di < n; di++)
                if (field.MaterialAt(i0 + di, j0 - 1, k0 + dk) == material) count++;
            return count;
        }
    }
}
