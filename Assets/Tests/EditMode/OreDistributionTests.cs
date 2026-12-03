using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 3장 자원 분포 — 확률 곡선(순수 함수) 검증.
    ///
    /// B-1 이전에는 이 파일이 생성된 지형을 칸마다 세어 확률과 5시그마로 대조했다. 광석이 칸별 해시가 아니라 **덩어리**로 바뀌면서
    /// 그 검증은 "깊이별 광석 부피 비율" 로 바뀌어 TerrainOreTests 로 옮겼다 (곡선 → 덩어리 부피 → 깎은 부피당 기대 개수).
    /// 여기에는 곡선 자체(밴드 표·등장 깊이·호스트 지층·드랍)만 남는다.
    /// </summary>
    public class OreDistributionTests
    {
        [Test]
        public void 확률_곡선이_SPEC_표와_같다()
        {
            foreach (var band in OreDistribution.Bands)
            {
                Assert.AreEqual(0f, OreDistribution.ChanceAt(band, band.MinDepth - 1), $"{band.Ore}: 등장 깊이 위는 0");
                Assert.AreEqual(band.MinChance, OreDistribution.ChanceAt(band, band.MinDepth), 1e-6f, $"{band.Ore}: 등장 깊이의 확률");
                Assert.AreEqual(band.MaxChance, OreDistribution.ChanceAt(band, band.RampEndDepth), 1e-6f, $"{band.Ore}: 램프 끝의 확률");
                Assert.AreEqual(band.MaxChance, OreDistribution.ChanceAt(band, band.RampEndDepth + 10), 1e-6f, $"{band.Ore}: 램프 끝 이후는 포화 유지");

                float mid = OreDistribution.ChanceAt(band, (band.MinDepth + band.RampEndDepth) / 2);
                Assert.Greater(mid, band.MinChance, $"{band.Ore}: 램프 중간이 시작값보다 커야 한다");
                Assert.Less(mid, band.MaxChance, $"{band.Ore}: 램프 중간이 끝값보다 작아야 한다");
            }
        }

        [Test]
        public void 등장_깊이가_SPEC_표와_같다()
        {
            var expected = new System.Collections.Generic.Dictionary<BlockType, int>
            {
                { BlockType.CopperOre, 3 }, { BlockType.IronOre, 12 }, { BlockType.GoldOre, 27 },
                { BlockType.DiamondOre, 40 }, { BlockType.EmeraldOre, 40 },
            };
            foreach (var band in OreDistribution.Bands)
            {
                int first = -1;
                for (int d = 0; d < WorldSettings.Depth; d++)
                    if (OreDistribution.ChanceAt(band, d) > 0f) { first = d; break; }
                Assert.AreEqual(expected[band.Ore], first, $"{band.Ore} 최초 등장 깊이");
            }
        }

        [Test]
        public void 깊을수록_등장_확률이_높아진다()
        {
            foreach (var band in OreDistribution.Bands)
            {
                float previous = 0f;
                for (int d = band.MinDepth; d <= band.RampEndDepth; d++)
                {
                    float c = OreDistribution.ChanceAt(band, d);
                    Assert.GreaterOrEqual(c, previous, $"{band.Ore} 깊이 {d}: 확률이 줄었다");
                    previous = c;
                }
            }
        }

        [Test]
        public void 밴드는_희귀한_순서다_덩어리_생성_순서가_이걸_따른다()
        {
            // TerrainGenerator 는 이 순서(다이아 → 에메랄드 → 금 → 철 → 구리)로 덩어리를 박는다 — 희귀한 것이 뒤에 밀려나지 않게.
            float previous = 0f;
            foreach (var band in OreDistribution.Bands)
            {
                Assert.GreaterOrEqual(band.MaxChance, previous, $"{band.Ore} 가 더 희귀한 광석 뒤에 와야 한다");
                previous = band.MaxChance;
            }
        }

        [Test]
        public void 암반층은_광석을_품지_못한다()
        {
            foreach (var type in new[] { BlockType.BedrockA, BlockType.BedrockB, BlockType.BedrockC, BlockType.BedrockBottom })
                Assert.IsFalse(OreDistribution.CanHostOre(type), $"{type} 가 광석을 품는다");
            foreach (var type in new[] { BlockType.Dirt, BlockType.WeakStone, BlockType.HardStone, BlockType.DeepStone, BlockType.Quartzite, BlockType.AbyssalStone })
                Assert.IsTrue(OreDistribution.CanHostOre(type), $"{type} 는 광석을 품어야 한다");
        }

        [Test]
        public void 광석_아이템_1개는_광석_재질_1m3다()
        {
            // 옛 규칙: 광석 블록(1m³) 하나 = 아이템 1개. B-1: 광석 재질 1m³ 를 깎을 때마다 아이템 1개 — 같은 부피에서 같은 기대 개수(경제 보존).
            Debug.Log($"[검증] 광석 블록당 드랍 {OreDistribution.DropPerOreBlock}개, 아이템 1개당 광석 재질 {TerrainGenerator.OreVolumePerItem}m³");
            Assert.AreEqual(1, OreDistribution.DropPerOreBlock);
            Assert.AreEqual(1f, TerrainGenerator.OreVolumePerItem);
        }
    }
}
