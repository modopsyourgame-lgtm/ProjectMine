using System;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 밀도 표현 규약. 밀도는 0~1 실수를 ushort 로 양자화해 들고 있다 (Full = 1.0).
    ///
    /// float 로 두지 않는 이유 세 가지:
    ///  1. 세이브 왕복이 비트 단위로 정확하다 — "저장 전후 전 표본이 같다" 를 정수 비교로 단언할 수 있다.
    ///  2. 표본 2백만 개가 4MB 로 줄어든다 (float 은 8MB).
    ///  3. Job/Burst 로 옮길 때 기기 간 부동소수 오차 걱정이 없다 (경계 판정이 정수 비교다).
    /// 해상도는 1/32768 이라, 곡괭이가 한 틱에 줄이는 가장 작은 밀도(약 0.001 = 32 단위)도 그대로 쌓인다.
    /// </summary>
    public static class DensityScale
    {
        /// <summary>꽉 찬 고체(1.0).</summary>
        public const int Full = 32768;

        /// <summary>표면(0.5). 밀도 ≥ Iso 인 표본이 "고체" 다.</summary>
        public const int Iso = Full / 2;

        public const float Inverse = 1f / Full;

        public static bool IsSolid(ushort d) => d >= Iso;

        public static float ToFloat(ushort d) => d * Inverse;

        public static ushort FromFloat(float f)
        {
            int v = Mathf.RoundToInt(f * Full);
            return (ushort)(v < 0 ? 0 : (v > Full ? Full : v));
        }

        /// <summary>
        /// 부호 있는 거리(m, 양수 = 공기 쪽)를 밀도로. 표면에서 0.5, 미터당 1 의 기울기로 내려가 ±0.5m 밖은 0/1 로 포화한다.
        /// 평면이든 비스듬한 면이든 선형이라 표본 사이 보간 위치가 표면에 정확히 놓인다 — 그래서 경사로·벽이 계단 없이 매끈하다.
        /// </summary>
        public static ushort FromSignedDistance(float meters) => FromFloat(0.5f - meters);
    }

    /// <summary>
    /// 지형 데이터 전부: 표본마다 밀도(ushort)와 재질(byte = <see cref="BlockType"/>).
    /// 표본 (i,j,k) 의 월드 위치는 ((i+0.5)h, MinY+(j+0.5)h, (k+0.5)h) 다 (<see cref="WorldSettings"/>).
    ///
    /// 맵 밖 표본의 값은 "지표(y=0)를 경계로 한 무한한 반공간" 으로 읽힌다 — 위쪽은 공기, 아래·옆은 고체.
    /// 그래서 맵 옆면·밑면은 닫힌 면이 안 생기고(굴이 맵 끝까지 가면 거기서 벽으로 끝난다), 윗면은 y=0 평면 그대로
    /// 바깥(지상 박스)과 같은 높이로 이어진다. 맵 밖 값은 데이터가 아니라 함수라 저장하지 않는다.
    /// </summary>
    public sealed class DensityField
    {
        public const int SX = WorldSettings.SamplesX;
        public const int SY = WorldSettings.SamplesY;
        public const int SZ = WorldSettings.SamplesZ;

        /// <summary>표본 인덱스 = (j*SZ + k)*SX + i. x 가 가장 빠르게 변한다.</summary>
        public readonly ushort[] Density = new ushort[SX * SY * SZ];

        /// <summary>재질. 밀도가 0 이 되어도 안 바뀐다 — 깎기는 밀도만 건드린다. 재질을 쓰는 곳은 평탄화(채운 바닥)와 치트 광맥(F9)뿐이고, 세이브가 재질 변화분으로 저장한다.</summary>
        public readonly byte[] Material = new byte[SX * SY * SZ];

        public static int Index(int i, int j, int k) => (j * SZ + k) * SX + i;

        public static bool InRange(int i, int j, int k) =>
            (uint)i < SX && (uint)j < SY && (uint)k < SZ;

        // --- 맵 밖 규칙 ---

        /// <summary>맵 밖(또는 위쪽 경계 위) 표본 높이 j 의 밀도 — 지표 평면을 연장한 값.</summary>
        public static ushort OutsideDensity(int j)
        {
            float y = WorldSettings.SampleCenterY(j);
            return DensityScale.FromSignedDistance(y);   // y>0 이면 공기 쪽, y<0 이면 고체 쪽
        }

        public static BlockType OutsideMaterial(int j)
        {
            int depth = WorldSettings.DepthOf(Mathf.FloorToInt(WorldSettings.SampleCenterY(j)));
            if (depth < 0) return BlockType.Air;
            if (depth >= WorldSettings.Depth) return BlockType.BedrockBottom;
            return WorldSettings.BlockAtDepth(depth);
        }

        // --- 읽기 (맵 밖 안전) ---

        public ushort DensityAt(int i, int j, int k) =>
            InRange(i, j, k) ? Density[Index(i, j, k)] : OutsideDensity(j);

        public BlockType MaterialAt(int i, int j, int k) =>
            InRange(i, j, k) ? (BlockType)Material[Index(i, j, k)] : OutsideMaterial(j);

        public bool IsSolidSample(int i, int j, int k) => DensityAt(i, j, k) >= DensityScale.Iso;

        /// <summary>월드 좌표의 보간 밀도(0~1). 표본 사이를 삼선형으로 잇는다 — 메쉬 표면과 같은 장이다.</summary>
        public float Sample(Vector3 p)
        {
            float u = p.x / WorldSettings.SampleSize - 0.5f;
            float v = (p.y - WorldSettings.MinY) / WorldSettings.SampleSize - 0.5f;
            float w = p.z / WorldSettings.SampleSize - 0.5f;
            int i0 = Mathf.FloorToInt(u), j0 = Mathf.FloorToInt(v), k0 = Mathf.FloorToInt(w);
            float fx = u - i0, fy = v - j0, fz = w - k0;

            float c000 = DensityAt(i0, j0, k0), c100 = DensityAt(i0 + 1, j0, k0);
            float c010 = DensityAt(i0, j0 + 1, k0), c110 = DensityAt(i0 + 1, j0 + 1, k0);
            float c001 = DensityAt(i0, j0, k0 + 1), c101 = DensityAt(i0 + 1, j0, k0 + 1);
            float c011 = DensityAt(i0, j0 + 1, k0 + 1), c111 = DensityAt(i0 + 1, j0 + 1, k0 + 1);

            float x00 = c000 + (c100 - c000) * fx, x10 = c010 + (c110 - c010) * fx;
            float x01 = c001 + (c101 - c001) * fx, x11 = c011 + (c111 - c011) * fx;
            float y0 = x00 + (x10 - x00) * fy, y1 = x01 + (x11 - x01) * fy;
            return (y0 + (y1 - y0) * fz) * DensityScale.Inverse;
        }

        /// <summary>
        /// 이 점 가까이의 재질. 점을 둘러싼 8개 표본 중 고체인 것 가운데 가장 가까운 것의 재질을 준다.
        /// 고체가 하나도 없으면 Air. 표면 위의 조준점은 바로 뒤에 고체 표본이 있으므로 "맞힌 재질" 이 된다.
        /// </summary>
        public BlockType MaterialNear(Vector3 p)
        {
            float u = p.x / WorldSettings.SampleSize - 0.5f;
            float v = (p.y - WorldSettings.MinY) / WorldSettings.SampleSize - 0.5f;
            float w = p.z / WorldSettings.SampleSize - 0.5f;
            int i0 = Mathf.FloorToInt(u), j0 = Mathf.FloorToInt(v), k0 = Mathf.FloorToInt(w);

            float best = float.MaxValue;
            BlockType result = BlockType.Air;
            for (int dk = 0; dk <= 1; dk++)
            for (int dj = 0; dj <= 1; dj++)
            for (int di = 0; di <= 1; di++)
            {
                int i = i0 + di, j = j0 + dj, k = k0 + dk;
                if (DensityAt(i, j, k) < DensityScale.Iso) continue;
                float ex = u - i, ey = v - j, ez = w - k;
                float d = ex * ex + ey * ey + ez * ez;
                if (d >= best) continue;
                best = d;
                result = MaterialAt(i, j, k);
            }
            return result;
        }

        /// <summary>밀도 기울기(고체 쪽을 향함)의 바깥 방향 = 표면 법선. 기울기가 0 이면 위쪽.</summary>
        public Vector3 SurfaceNormal(Vector3 p)
        {
            float e = WorldSettings.SampleSize * 0.5f;
            float gx = Sample(new Vector3(p.x + e, p.y, p.z)) - Sample(new Vector3(p.x - e, p.y, p.z));
            float gy = Sample(new Vector3(p.x, p.y + e, p.z)) - Sample(new Vector3(p.x, p.y - e, p.z));
            float gz = Sample(new Vector3(p.x, p.y, p.z + e)) - Sample(new Vector3(p.x, p.y, p.z - e));
            var n = new Vector3(-gx, -gy, -gz);
            float m = n.magnitude;
            return m < 1e-6f ? Vector3.up : n / m;
        }

        /// <summary>밀도 ≥ Iso 인 표본 수.</summary>
        public int CountSolidSamples()
        {
            int count = 0;
            for (int n = 0; n < Density.Length; n++)
                if (Density[n] >= DensityScale.Iso) count++;
            return count;
        }

        /// <summary>밀도 합 × 표본 부피 (m³). 깎인 질량 계산·테스트용.</summary>
        public double TotalMass()
        {
            long sum = 0;
            for (int n = 0; n < Density.Length; n++) sum += Density[n];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        public void CopyFrom(DensityField other)
        {
            Array.Copy(other.Density, Density, Density.Length);
            Array.Copy(other.Material, Material, Material.Length);
        }
    }
}
