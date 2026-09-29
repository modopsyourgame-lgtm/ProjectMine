using System.Text;
using NUnit.Framework;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 암반층 경도 조정(A 8.0 → 4.0 / B 12.0 → 6.0) 검증.
    ///
    /// 핵심은 두 가지다.
    ///   1. 파괴 시간이 의도한 값과 정확히 맞는가
    ///   2. **티어 판정이 하나도 변하지 않았는가** — 경도는 "얼마나 오래" 이고
    ///      티어는 "가능한가" 다. 둘은 독립이어야 하는데 같은 표에 있어서 헷갈리기 쉽다.
    /// </summary>
    public class BedrockTuningTests
    {
        [Test]
        public void 암반층_경도가_절반으로_낮아졌다()
        {
            Debug.Log("[검증] 암반층 경도" + System.Environment.NewLine +
                      $"        암반층 A: {BlockDatabase.Hardness(BlockType.BedrockA):0.0} (이전 8.0)" + System.Environment.NewLine +
                      $"        암반층 B: {BlockDatabase.Hardness(BlockType.BedrockB):0.0} (이전 12.0)");

            Assert.AreEqual(4f, BlockDatabase.Hardness(BlockType.BedrockA), 0.001f);
            Assert.AreEqual(6f, BlockDatabase.Hardness(BlockType.BedrockB), 0.001f);
        }

        [Test]
        public void 조정_후_파괴_시간이_의도한_값과_맞는다()
        {
            var sb = new StringBuilder("[검증] 암반층 파괴 시간 (조정 후)" + System.Environment.NewLine);
            sb.AppendLine("        블록          경도    나무      철      강철");
            sb.AppendLine("        ------------------------------------------------");

            foreach (var type in new[] { BlockType.BedrockA, BlockType.BedrockB, BlockType.BedrockC })
            {
                sb.Append($"        {type,-12} {BlockDatabase.Hardness(type),6:0.0}");
                foreach (var tier in new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel })
                {
                    float t = BlockDatabase.BreakTime(type, tier);
                    sb.Append(float.IsInfinity(t) ? $"{"불가",8}" : $"{t,8:0.00}초");
                }
                sb.AppendLine();
            }
            Debug.Log(sb.ToString());

            // 암반층 A: 철 2.00초 / 강철 1.00초
            Assert.AreEqual(2.00f, BlockDatabase.BreakTime(BlockType.BedrockA, PickaxeTier.Iron), 0.001f);
            Assert.AreEqual(1.00f, BlockDatabase.BreakTime(BlockType.BedrockA, PickaxeTier.Steel), 0.001f);

            // 암반층 B: 강철 1.50초
            Assert.AreEqual(1.50f, BlockDatabase.BreakTime(BlockType.BedrockB, PickaxeTier.Steel), 0.001f);

            // 옛 바닥 암반(BedrockC)은 곡괭이(강철까지)로는 그대로 불가 — 2e-1부터 드릴 전용이다
            foreach (var tier in new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel })
                Assert.AreEqual(float.PositiveInfinity,
                                BlockDatabase.BreakTime(BlockType.BedrockC, tier),
                                $"{tier} 로 옛 바닥 암반이 뚫린다");

            // 드릴로는 뚫린다 — 10.0 / 8 = 1.25초
            Assert.AreEqual(1.25f, BlockDatabase.BreakTime(BlockType.BedrockC, PickaxeTier.Drill), 0.001f);
        }

        [Test]
        public void 경도를_낮춰도_티어_통과_판정은_그대로다()
        {
            // 경도는 "얼마나 오래", 티어는 "가능한가". 조정이 후자를 건드리면 안 된다.
            var expected = new (BlockType type, PickaxeTier tier, bool canBreak)[]
            {
                (BlockType.BedrockA, PickaxeTier.Wood,  false),
                (BlockType.BedrockA, PickaxeTier.Iron,  true),
                (BlockType.BedrockA, PickaxeTier.Steel, true),
                (BlockType.BedrockB, PickaxeTier.Wood,  false),
                (BlockType.BedrockB, PickaxeTier.Iron,  false),   // 여전히 강철 전용이다
                (BlockType.BedrockB, PickaxeTier.Steel, true),
                (BlockType.BedrockC, PickaxeTier.Wood,  false),
                (BlockType.BedrockC, PickaxeTier.Iron,  false),
                (BlockType.BedrockC, PickaxeTier.Steel, false),   // 2e-1부터 드릴 전용 — 강철까지는 여전히 불가
                (BlockType.BedrockC, PickaxeTier.Drill, true),
                (BlockType.BedrockBottom, PickaxeTier.Drill, false),   // 맵 최하단은 드릴로도 불가
            };

            var sb = new StringBuilder("[검증] 곡괭이 티어별 암반층 통과 여부 (경도 조정 전과 동일해야 한다)"
                                       + System.Environment.NewLine);
            foreach (var (type, tier, canBreak) in expected)
            {
                bool actual = BlockDatabase.CanBreak(type, tier);
                sb.AppendLine($"        {type,-14} + {tier,-6} → {(actual ? "가능" : "불가")}");
                Assert.AreEqual(canBreak, actual, $"{type} + {tier} 의 통과 판정이 바뀌었다");
            }

            sb.AppendLine($"        필요 티어: A={(PickaxeTier)BlockDatabase.RequiredTier(BlockType.BedrockA)} / " +
                          $"B={(PickaxeTier)BlockDatabase.RequiredTier(BlockType.BedrockB)} / " +
                          $"옛바닥(C)={(PickaxeTier)BlockDatabase.RequiredTier(BlockType.BedrockC)} / " +
                          $"맵최하단={BlockDatabase.RequiredTier(BlockType.BedrockBottom)}(=Unbreakable)");
            Debug.Log(sb.ToString());

            Assert.AreEqual((int)PickaxeTier.Iron, BlockDatabase.RequiredTier(BlockType.BedrockA));
            Assert.AreEqual((int)PickaxeTier.Steel, BlockDatabase.RequiredTier(BlockType.BedrockB));
            Assert.AreEqual((int)PickaxeTier.Drill, BlockDatabase.RequiredTier(BlockType.BedrockC),
                "옛 바닥 암반은 2e-1부터 Unbreakable 이 아니라 Drill 티어여야 한다");
            Assert.AreEqual(BlockDatabase.Unbreakable, BlockDatabase.RequiredTier(BlockType.BedrockBottom));
        }

        [Test]
        public void 다른_블록의_경도는_건드리지_않았다()
        {
            var untouched = new (BlockType type, float hardness)[]
            {
                (BlockType.Dirt, 0.5f),
                (BlockType.WeakStone, 1.2f),
                (BlockType.HardStone, 2.5f),
                (BlockType.DeepStone, 4.0f),
            };

            var sb = new StringBuilder("[검증] 손대지 않은 블록의 경도" + System.Environment.NewLine);
            foreach (var (type, hardness) in untouched)
            {
                sb.AppendLine($"        {type,-12} {BlockDatabase.Hardness(type):0.0} (기대 {hardness:0.0})");
                Assert.AreEqual(hardness, BlockDatabase.Hardness(type), 0.001f, $"{type} 경도가 바뀌었다");
            }

            // 광석은 모암 경도를 따른다 — 이 규칙도 그대로다
            sb.AppendLine($"        광석(깊이 5): 구리 {BlockDatabase.Hardness(BlockType.CopperOre, 5):0.0} " +
                          $"= 모암 {BlockDatabase.Hardness(WorldSettings.BlockAtDepth(5)):0.0}");
            Debug.Log(sb.ToString());

            Assert.AreEqual(BlockDatabase.Hardness(WorldSettings.BlockAtDepth(5)),
                            BlockDatabase.Hardness(BlockType.CopperOre, 5), 0.001f);
        }

        [Test]
        public void 암반_관문_통과에_드는_시간을_계산한다()
        {
            // 암반층은 두께 2블록이다. 관문 하나를 뚫는 데 실제로 걸리는 시간.
            int thickness = WorldSettings.BedrockAThickness;
            float aIron = BlockDatabase.BreakTime(BlockType.BedrockA, PickaxeTier.Iron) * thickness;
            float aSteel = BlockDatabase.BreakTime(BlockType.BedrockA, PickaxeTier.Steel) * thickness;
            float bSteel = BlockDatabase.BreakTime(BlockType.BedrockB, PickaxeTier.Steel)
                           * WorldSettings.BedrockBThickness;

            Debug.Log("[검증] 암반 관문 통과 시간 (두께 2블록)" + System.Environment.NewLine +
                      $"        암반층 A + 철   : {aIron:0.00}초 (이전 16.00초)" + System.Environment.NewLine +
                      $"        암반층 A + 강철 : {aSteel:0.00}초 (이전 8.00초)" + System.Environment.NewLine +
                      $"        암반층 B + 강철 : {bSteel:0.00}초 (이전 6.00초)" + System.Environment.NewLine +
                      "        관문은 티어로 막는 장치다. 통과할 수 있으면 오래 걸리지 않아야 한다");

            Assert.AreEqual(4.00f, aIron, 0.001f);
            Assert.AreEqual(2.00f, aSteel, 0.001f);
            Assert.AreEqual(3.00f, bSteel, 0.001f);
        }

        // --- 파괴 불가 안내 문구 ---

        [Test]
        public void 차단_사유별_안내_문구가_맞는다()
        {
            var cases = new (MiningBlocker blocker, BlockType target, string expected)[]
            {
                (MiningBlocker.TierTooLow, BlockType.BedrockA, "철 곡괭이 필요"),
                (MiningBlocker.TierTooLow, BlockType.BedrockB, "강철 곡괭이 필요"),
                (MiningBlocker.TierTooLow, BlockType.BedrockC, "드릴 필요"),
                (MiningBlocker.Unbreakable, BlockType.BedrockBottom, "더 깊이 팔 수 없다"),
                (MiningBlocker.NoPickaxe, BlockType.Dirt, "곡괭이 필요"),
                (MiningBlocker.InventoryFull, BlockType.CopperOre, "인벤토리가 가득 찼다"),
                (MiningBlocker.None, BlockType.Dirt, ""),
            };

            var sb = new StringBuilder("[검증] 파괴 불가 사유별 안내 문구" + System.Environment.NewLine);
            foreach (var (blocker, target, expected) in cases)
            {
                string actual = MiningBlockerText.Of(blocker, target);
                sb.AppendLine($"        {blocker,-14} ({target,-13}) → " +
                              (actual == "" ? "(표시 없음)" : $"\"{actual}\""));
                Assert.AreEqual(expected, actual, $"{blocker} 문구가 다르다");
            }
            Debug.Log(sb.ToString());
        }
    }
}
