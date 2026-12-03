using System;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// float 상자 → 표본 범위 변환. EditMode 의 <c>TerrainTestHelpers</c> 와 PlayMode 의 <c>MiningRig</c> 가 같은 루프를 따로 복사해 갖고 있었다(어셈블리가 달라 서로 못 썼다).
    /// 구현은 여기 한 곳이고, **두 가지 경계 규약은 그대로 둘 다 남긴다** — 호출부가 규약에 맞춘 보정값(-9.9f 같은)을 이미 쓰고 있어서 하나로 합치면 수백 곳의 결과가 달라진다:
    ///
    ///  - <b>양끝 포함</b>(<see cref="InclusiveRange"/>): 표본 인덱스 <c>SampleIndexOf(min)..SampleIndexOf(max)</c>. 정수 max 면 표본 중심이 max+0.25 인 층이 **하나 더** 포함된다.
    ///    구 깎기 측정엔 무해하지만 칸 정렬 무대엔 틀리다 → 칸 무대는 <see cref="CellStage"/> 를 써라.
    ///  - <b>반열림</b>(<see cref="HalfOpenRange"/>): 표본 **중심**이 [min, max) 안인 표본. 경계가 표본 중심과 겹쳐도 개수가 안 흔들린다.
    ///
    /// 정수 칸을 다루는 새 무대는 이 클래스가 아니라 <see cref="CellStage"/> 다.
    /// </summary>
    public static class SampleStage
    {
        /// <summary>양끝 포함 범위(맵으로 잘림). 범위가 비면 i0 &gt; i1 같은 역전이 남는다 — ForEach 는 그냥 아무것도 안 돈다.</summary>
        public static void InclusiveRange(Vector3 min, Vector3 max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)
        {
            i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)); i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
            j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)); j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
            k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)); k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));
        }

        /// <summary>양끝 포함 범위의 표본마다 action(밀도 배열 인덱스, i, j, k).</summary>
        public static void ForEachInclusive(Vector3 min, Vector3 max, Action<int, int, int, int> action)
        {
            InclusiveRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
                action(DensityField.Index(i, j, k), i, j, k);
        }

        /// <summary>표본 중심이 [min, max) 안인 표본의 인덱스 범위. 범위가 비면 false.</summary>
        public static bool HalfOpenRange(Vector3 min, Vector3 max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)
        {
            const float h = WorldSettings.SampleSize;
            i0 = Mathf.Max(0, Mathf.CeilToInt(min.x / h - 0.5f));
            i1 = Mathf.Min(DensityField.SX - 1, Mathf.CeilToInt(max.x / h - 0.5f) - 1);
            j0 = Mathf.Max(0, Mathf.CeilToInt((min.y - WorldSettings.MinY) / h - 0.5f));
            j1 = Mathf.Min(DensityField.SY - 1, Mathf.CeilToInt((max.y - WorldSettings.MinY) / h - 0.5f) - 1);
            k0 = Mathf.Max(0, Mathf.CeilToInt(min.z / h - 0.5f));
            k1 = Mathf.Min(DensityField.SZ - 1, Mathf.CeilToInt(max.z / h - 0.5f) - 1);
            return i0 <= i1 && j0 <= j1 && k0 <= k1;
        }

        /// <summary>반열림 범위의 표본마다 action(밀도 배열 인덱스, i, j, k). 돈 표본 수를 돌려준다.</summary>
        public static int ForEachHalfOpen(Vector3 min, Vector3 max, Action<int, int, int, int> action)
        {
            if (!HalfOpenRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)) return 0;
            int count = 0;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                action(DensityField.Index(i, j, k), i, j, k);
                count++;
            }
            return count;
        }
    }
}
