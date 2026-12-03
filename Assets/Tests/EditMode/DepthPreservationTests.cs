using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2e-1(광산 깊이 40→64 확장) 안전망의 B-1 판. 기존 깊이 0~39 **지층**(재질 표)이 그대로인지 실측 체크섬으로 증명한다.
    ///
    /// 옛 테스트는 PristineBlockAt(광석·광맥까지 칸마다 해시)으로 깊이 0~39 를 훑은 값(1742972716u)이었다. B-1 에서 광석이
    /// 칸별 해시에서 덩어리로 바뀌어 그 값은 필연적으로 달라진다 — 그래서 지층만 본다: 깊이별 재질(<see cref="WorldSettings.BlockAtDepth"/>)을
    /// 옛 순서(depth -> z -> x)로 FNV-1a 에 누적한 값이다. 광석·광맥은 이제 별도 테스트(TerrainOreTests)가 부피 비율로 본다.
    ///
    /// 두 가지를 함께 본다:
    ///  1. 지층 표 자체의 체크섬 — 경계가 한 칸이라도 움직이면 바뀐다 (기대값은 옛 표를 그대로 계산한 값).
    ///  2. 실제로 생성된 밀도 지형의 광석·광맥이 아닌 표본이 전부 그 표의 재질인가 — 생성기가 표를 제대로 쓰는지.
    /// </summary>
    public class DepthPreservationTests
    {
        const int Seed = 20260902;
        const int LegacyDepth = 40;   // 항상 "예전 0~39 구간"만 본다 — WorldSettings.Depth 를 보면 안 된다

        [Test]
        public void 깊이_0에서_39까지_지층_표_체크섬이_기존값과_같다()
        {
            uint hash = 2166136261u;
            for (int depth = 0; depth < LegacyDepth; depth++)
            {
                BlockType type = WorldSettings.BlockAtDepth(depth);
                for (int n = 0; n < WorldSettings.SizeX * WorldSettings.SizeZ; n++)
                    unchecked { hash = (hash ^ (byte)type) * 16777619u; }
            }

            Debug.Log($"[검증] 깊이 0~39 지층 표 체크섬 = {hash}u (0x{hash:X8})");
            Assert.AreEqual(3392011717u, hash, "깊이 0~39 지층 표가 기준값에서 벗어났다");
        }

        [Test]
        public void 생성된_지형의_모암_표본은_전부_지층_표_재질이다()
        {
            var world = TerrainTestHelpers.NewWorld(out var host, Seed);
            try
            {
                var f = world.Field;
                int mismatches = 0, checkedSamples = 0;
                string first = "";
                for (int j = 0; j < DensityField.SY; j++)
                {
                    int depth = TerrainGenerator.DepthOfLayer(j);
                    BlockType stratum = WorldSettings.BlockAtDepth(depth);
                    int start = j * DensityField.SX * DensityField.SZ;
                    for (int n = 0; n < DensityField.SX * DensityField.SZ; n++)
                    {
                        if (f.Density[start + n] < DensityScale.Iso) continue;
                        var m = (BlockType)f.Material[start + n];
                        if (OreDistribution.IsOre(m) || VeinDistribution.IsVein(m)) continue;   // 광석·광맥은 모암을 대체한다
                        checkedSamples++;
                        if (m == stratum) continue;
                        if (mismatches++ == 0) first = $"깊이 {depth} 표본 #{n}: {m} (기대 {stratum})";
                    }
                }
                Debug.Log($"[검증] 모암 표본 {checkedSamples:N0}개를 지층 표와 대조 — 불일치 {mismatches}개");
                Assert.AreEqual(0, mismatches, first);
            }
            finally { Object.DestroyImmediate(host); }
        }
    }
}
