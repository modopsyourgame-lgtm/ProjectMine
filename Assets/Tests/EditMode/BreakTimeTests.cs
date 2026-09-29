using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 3장 "블록마다 경도 값 있음, 곡괭이 티어에 따라 파괴 시간 결정"
    /// + SPEC 4장 곡괭이 표(1.0x / 2.0x / 4.0x, 통과 가능 암반) 검증.
    /// </summary>
    public class BreakTimeTests
    {
        [Test]
        public void 곡괭이_속도배율이_SPEC_표와_같다()
        {
            Assert.AreEqual(1f, PickaxeTier.Wood.SpeedMultiplier());
            Assert.AreEqual(2f, PickaxeTier.Iron.SpeedMultiplier());
            Assert.AreEqual(4f, PickaxeTier.Steel.SpeedMultiplier());
            Assert.AreEqual(8f, PickaxeTier.Drill.SpeedMultiplier());
        }

        [Test]
        public void 나무곡괭이는_어떤_암반층도_못_뚫는다()
        {
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockA, PickaxeTier.Wood));
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockB, PickaxeTier.Wood));
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockC, PickaxeTier.Wood));
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.Dirt, PickaxeTier.Wood));
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.WeakStone, PickaxeTier.Wood));
        }

        [Test]
        public void 철곡괭이는_암반층A만_뚫는다()
        {
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.BedrockA, PickaxeTier.Iron));
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockB, PickaxeTier.Iron));
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockC, PickaxeTier.Iron));
        }

        [Test]
        public void 강철곡괭이는_암반층B까지_뚫고_옛_바닥암반은_못_뚫는다()
        {
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.BedrockA, PickaxeTier.Steel));
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.BedrockB, PickaxeTier.Steel));
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockC, PickaxeTier.Steel),
                "옛 바닥 암반은 2e-1부터 드릴 전용이라 강철 곡괭이로는 뚫리면 안 된다");
        }

        [Test]
        public void 드릴은_옛_바닥암반을_뚫지만_맵_최하단은_못_뚫는다()
        {
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.BedrockC, PickaxeTier.Drill),
                "드릴은 옛 바닥 암반(깊이 38~39)을 뚫을 수 있어야 한다");
            Assert.IsFalse(BlockDatabase.CanBreak(BlockType.BedrockBottom, PickaxeTier.Drill),
                "맵 최하단(깊이 62~63)은 드릴로도 못 뚫어야 한다");
        }

        [Test]
        public void 티어가_모자라면_파괴시간이_무한대다()
        {
            Assert.AreEqual(float.PositiveInfinity, BlockDatabase.BreakTime(BlockType.BedrockA, PickaxeTier.Wood));
            Assert.AreEqual(float.PositiveInfinity, BlockDatabase.BreakTime(BlockType.BedrockC, PickaxeTier.Steel));
            Assert.AreEqual(float.PositiveInfinity, BlockDatabase.BreakTime(BlockType.BedrockBottom, PickaxeTier.Drill));
        }

        [Test]
        public void 파괴시간은_경도를_속도배율로_나눈_값이다()
        {
            Assert.AreEqual(BlockDatabase.Hardness(BlockType.HardStone) / 2f,
                            BlockDatabase.BreakTime(BlockType.HardStone, PickaxeTier.Iron), 1e-4f);
            Assert.AreEqual(BlockDatabase.Hardness(BlockType.DeepStone) / 4f,
                            BlockDatabase.BreakTime(BlockType.DeepStone, PickaxeTier.Steel), 1e-4f);
        }

        [Test]
        public void 광석은_그_깊이의_모암과_같은_시간이_걸린다()
        {
            // SPEC 밖 규칙이지만 "파는 시간이 갑자기 달라지면 혼란스럽다" 는 요구에 따른 것이다.
            var cases = new (int depth, BlockType ore, BlockType host)[]
            {
                (5,  BlockType.CopperOre, BlockType.WeakStone),
                (15, BlockType.IronOre,   BlockType.HardStone),
                (15, BlockType.CopperOre, BlockType.HardStone),
                (30, BlockType.GoldOre,   BlockType.DeepStone),
                (30, BlockType.IronOre,   BlockType.DeepStone),
            };

            var sb = new StringBuilder("[검증] 광석 경도 = 모암 경도" + System.Environment.NewLine);
            foreach (var (depth, ore, host) in cases)
            {
                float oreHardness = BlockDatabase.Hardness(ore, depth);
                float hostHardness = BlockDatabase.Hardness(host);
                sb.AppendLine($"        깊이 {depth,2}: {ore,-10} {oreHardness:0.0}초 vs 모암 {host,-10} {hostHardness:0.0}초");
                Assert.AreEqual(hostHardness, oreHardness, 1e-4f, $"깊이 {depth} 의 {ore}");
            }
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 광석은_나무_곡괭이로_캘_수_있다()
        {
            // 광석은 암반층에 생기지 않으므로 티어 제약이 없어야 한다.
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.CopperOre, PickaxeTier.Wood));
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.IronOre, PickaxeTier.Wood));
            Assert.IsTrue(BlockDatabase.CanBreak(BlockType.GoldOre, PickaxeTier.Wood));
        }

        [Test]
        public void 파괴시간_표를_출력한다()
        {
            var types = new[]
            {
                BlockType.Dirt, BlockType.WeakStone, BlockType.BedrockA,
                BlockType.HardStone, BlockType.BedrockB, BlockType.DeepStone, BlockType.BedrockC,
                BlockType.Quartzite, BlockType.AbyssalStone, BlockType.BedrockBottom,
            };

            var sb = new StringBuilder("[검증] 블록별 파괴 시간 (초)\n");
            sb.AppendLine($"{"블록",-14}{"경도",6}{"나무",10}{"철",10}{"강철",10}{"드릴",10}");
            foreach (var t in types)
            {
                sb.AppendLine($"{t,-14}{BlockDatabase.Hardness(t),6:0.0}" +
                              $"{Fmt(BlockDatabase.BreakTime(t, PickaxeTier.Wood)),10}" +
                              $"{Fmt(BlockDatabase.BreakTime(t, PickaxeTier.Iron)),10}" +
                              $"{Fmt(BlockDatabase.BreakTime(t, PickaxeTier.Steel)),10}" +
                              $"{Fmt(BlockDatabase.BreakTime(t, PickaxeTier.Drill)),10}");
            }
            Debug.Log(sb.ToString());
            Assert.Pass();
        }

        static string Fmt(float seconds) => float.IsInfinity(seconds) ? "불가" : seconds.ToString("0.00");
    }
}
