using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 1장 시작 루프(사금 → 곡괭이 → 광산)가 수치로 성립하는지 검증한다.
    ///
    /// 핵심 기준: **얕은 층 채굴이 계곡 사금보다 확실히 나아야 한다.**
    /// 그렇지 않으면 곡괭이를 사고도 사금을 캐는 게 이득이라 광산에 들어갈 이유가 없어진다.
    ///
    /// 여기서 쓰는 수치는 전부 실제 코드(BlockDatabase / OreDistribution / PriceTable /
    /// GoldPanning)에서 읽는다. 하드코딩한 기대값을 다시 읽는 게 아니다.
    /// </summary>
    public class BalanceTests
    {
        /// <summary>시작 루프가 깨지지 않으려면 얕은 층 채굴이 사금의 몇 배여야 하는가.</summary>
        const float RequiredShallowRatio = 1.5f;

        /// <summary>이 값들에서 표를 만든다.</summary>
        static readonly int[] SampleDepths = { 5, 20, 37 };

        static readonly PickaxeTier[] Tiers =
        {
            PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel
        };

        /// <summary>
        /// 사금 초당 수익. GoldPanning 기본값에서 읽는다 (홀드 시간이나 산출량을 바꾸면 따라온다).
        /// </summary>
        static float PanningPerSecond(out float hold, out float avgYield, out int price)
        {
            var go = new GameObject("PanningProbe");
            try
            {
                var panning = go.AddComponent<GoldPanning>();
                panning.enabled = false;   // Update 가 돌지 않게 한다
                hold = panning.holdSeconds;
                avgYield = (panning.minYield + panning.maxYield) / 2f;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }

            price = PriceTable.SellPrice(ItemType.GoldDust);
            return avgYield * price / hold;
        }

        /// <summary>
        /// 그 깊이를 그 곡괭이로 무작정 팠을 때의 초당 수익 기대값.
        /// = (블록당 광석 기대 가치) / (블록 하나 파는 시간)
        ///
        /// 광석을 골라 캐지 않고 **아무 블록이나 파는** 하한 추정이다.
        /// 실제로는 벽에 보이는 광맥을 노리므로 이보다 높다.
        /// </summary>
        static float MiningPerSecond(int depth, PickaxeTier tier, out float valuePerBlock, out float secondsPerBlock)
        {
            var stratum = WorldSettings.BlockAtDepth(depth);

            valuePerBlock = 0f;
            foreach (var band in OreDistribution.Bands)
            {
                float chance = OreDistribution.ChanceAt(band, depth);
                if (chance <= 0f) continue;
                var drop = ItemDatabase.DropOf(band.Ore);
                valuePerBlock += chance * OreDistribution.DropPerOreBlock * PriceTable.SellPrice(drop);
            }

            secondsPerBlock = BlockDatabase.BreakTime(stratum, tier);
            if (float.IsInfinity(secondsPerBlock)) return 0f;
            return valuePerBlock / secondsPerBlock;
        }

        [Test]
        public void 얕은_층_채굴이_사금보다_1점5배_이상_벌린다()
        {
            float panning = PanningPerSecond(out float hold, out float avgYield, out int dustPrice);

            const int depth = 5;
            const PickaxeTier tier = PickaxeTier.Wood;
            float mining = MiningPerSecond(depth, tier, out float valuePerBlock, out float secondsPerBlock);
            float ratio = mining / panning;

            var sb = new StringBuilder("[검증] SPEC 1장 시작 루프: 깊이 5 나무 곡괭이 vs 계곡 사금" + System.Environment.NewLine);
            sb.AppendLine($"        사금  : 홀드 {hold:0.#}초에 평균 {avgYield:0.#}개 x {dustPrice} = 초당 {panning:0.00}");
            sb.AppendLine($"        광산  : {WorldSettings.BlockAtDepth(depth)} 블록당 {secondsPerBlock:0.00}초, " +
                          $"블록당 기대 가치 {valuePerBlock:0.000} = 초당 {mining:0.00}");
            sb.AppendLine($"        비율  : {ratio:0.00}배 (기준 {RequiredShallowRatio:0.0}배 이상)");
            sb.AppendLine($"        구리 개당 판매가 {PriceTable.SellPrice(ItemType.CopperOre)}, " +
                          $"등장 확률 {ChanceOf(BlockType.CopperOre, depth) * 100f:0.000}%");
            Debug.Log(sb.ToString());

            Assert.Greater(ratio, RequiredShallowRatio,
                $"깊이 {depth} 나무 곡괭이 수익이 사금의 {ratio:0.00}배뿐이다. " +
                "이러면 곡괭이를 사고도 사금을 캐는 게 이득이라 SPEC 1장 루프가 끊긴다");
        }

        /// <summary>
        /// 규칙이 깨지는 임계값을 못 박아 둔다.
        ///
        /// BlockDatabase 의 경도표에는 "감각이 안 맞으면 이 표만 고치면 된다" 고 적혀 있어
        /// 실제로 만질 가능성이 높은 값이다. 약한 돌 경도를 올리거나 기준가를 내리면
        /// 위의 1.5배 규칙이 조용히 깨진다. 얼마나 여유가 있는지 숫자로 남긴다.
        /// </summary>
        [Test]
        public void 밸런스_규칙이_깨지는_임계값을_기록한다()
        {
            float panning = PanningPerSecond(out _, out _, out _);
            float required = RequiredShallowRatio * panning;      // 초당 이만큼은 나와야 한다

            const int depth = 5;
            float chance = ChanceOf(BlockType.CopperOre, depth);
            float hardness = BlockDatabase.Hardness(WorldSettings.BlockAtDepth(depth));

            // 현재 경도에서 규칙을 만족하는 최소 구리 가격
            float minCopperPrice = required * hardness / chance;
            // 현재 가격에서 규칙을 만족하는 최대 약한돌 경도
            float maxHardness = PriceTable.SellPrice(ItemType.CopperOre) * chance / required;

            int copper = PriceTable.SellPrice(ItemType.CopperOre);
            float margin = (copper - minCopperPrice) / minCopperPrice;

            Debug.Log("[검증] 1.5배 규칙의 임계값" + System.Environment.NewLine +
                      $"        구리 최소 가격  {minCopperPrice:0.00} (현재 {copper}, 여유 {margin * 100f:0.0}%)" + System.Environment.NewLine +
                      $"        약한돌 최대 경도 {maxHardness:0.000} (현재 {hardness:0.0})" + System.Environment.NewLine +
                      "        이 둘 중 하나라도 넘기면 얕은 층 채굴이 사금보다 못해진다");

            Assert.Greater(copper, minCopperPrice, "구리 가격이 임계값 아래다");
            Assert.Greater(maxHardness, hardness, "약한 돌 경도가 임계값 위다");
        }

        /// <summary>그 깊이에서 그 광석이 나올 확률. 밴드 배열 순서에 기대지 않는다.</summary>
        static float ChanceOf(BlockType ore, int depth)
        {
            foreach (var band in OreDistribution.Bands)
                if (band.Ore == ore) return OreDistribution.ChanceAt(band, depth);
            return 0f;
        }

        /// <summary>
        /// 그 깊이를 그 곡괭이로 실제로 "도달"할 수 있는가. 지층 경도가 아니라 관문 문제다.
        /// 암반층 A(깊이 10~11)는 철, B(25~26)는 강철이 있어야 뚫린다.
        /// 수익표에는 계산상 값이 찍히지만 도달 불가 조합은 플레이에 존재하지 않는다.
        /// </summary>
        static bool Reachable(int depth, PickaxeTier tier)
        {
            for (int d = 0; d <= depth; d++)
                if (!BlockDatabase.CanBreak(WorldSettings.BlockAtDepth(d), tier)) return false;
            return true;
        }

        [Test]
        public void 깊이별_곡괭이별_초당_수익표를_출력한다()
        {
            float panning = PanningPerSecond(out _, out _, out _);

            var sb = new StringBuilder("[검증] 깊이 x 곡괭이 초당 수익 (사금 = " + panning.ToString("0.00") + "/초)"
                                       + System.Environment.NewLine);
            sb.AppendLine("        깊이  지층         곡괭이  블록당초  블록당가치   초당수익   사금대비  도달");
            sb.AppendLine("        -----------------------------------------------------------------------------");

            foreach (int depth in SampleDepths)
            {
                var stratum = WorldSettings.BlockAtDepth(depth);
                foreach (var tier in Tiers)
                {
                    float perSec = MiningPerSecond(depth, tier, out float value, out float secs);
                    bool reachable = Reachable(depth, tier);
                    sb.AppendLine($"        {depth,4}  {stratum,-11}  {PriceTable.DisplayName(tier),-6}" +
                                  $"  {secs,7:0.000}  {value,10:0.000}  {perSec,9:0.00}  {perSec / panning,7:0.0}배" +
                                  $"  {(reachable ? "O" : "X 관문")}");
                }
            }

            // 도달 불가 행은 계산상의 값일 뿐이라, 티어별로 실제 갈 수 있는 최고 수익을 따로 뽑는다.
            sb.AppendLine();
            sb.AppendLine("        티어별 실제 도달 가능한 최고 수익 (관문 고려)");
            foreach (var tier in Tiers)
            {
                int bestDepth = -1;
                float best = 0f;
                for (int d = 0; d < WorldSettings.Depth; d++)
                {
                    if (!OreDistribution.CanHostOre(WorldSettings.BlockAtDepth(d))) continue;
                    if (!Reachable(d, tier)) continue;
                    float v = MiningPerSecond(d, tier, out _, out _);
                    if (v > best) { best = v; bestDepth = d; }
                }
                sb.AppendLine($"        {PriceTable.DisplayName(tier),-6} 깊이 {bestDepth,2} 에서 초당 {best,6:0.00} " +
                              $"({best / panning:0.0}배)");
            }
            Debug.Log(sb.ToString());

            // 표만 뽑고 끝내지 않는다. 깊이가 깊을수록, 티어가 높을수록 수익이 올라가야 한다.
            foreach (var tier in Tiers)
            {
                float shallow = MiningPerSecond(5, tier, out _, out _);
                float mid = MiningPerSecond(20, tier, out _, out _);
                float deep = MiningPerSecond(37, tier, out _, out _);
                Assert.Less(shallow, mid, $"{tier}: 깊이 20 이 깊이 5 보다 못 벌면 내려갈 이유가 없다");
                Assert.Less(mid, deep, $"{tier}: 깊이 37 이 깊이 20 보다 못 벌면 내려갈 이유가 없다");
            }

            foreach (int depth in SampleDepths)
            {
                float wood = MiningPerSecond(depth, PickaxeTier.Wood, out _, out _);
                float steel = MiningPerSecond(depth, PickaxeTier.Steel, out _, out _);
                Assert.AreEqual(4f, steel / wood, 0.001f,
                    $"깊이 {depth}: 강철은 나무의 4배여야 한다 (SPEC 4장 속도 배율)");
            }
        }

        [Test]
        public void 곡괭이_구매까지_걸리는_시간을_계산한다()
        {
            float panning = PanningPerSecond(out _, out _, out _);

            // SPEC 1장 루프대로 밟는다.
            //   맨손 → 사금으로 나무(100) → 얕은 층 채굴로 철(800) → 중간 층 채굴로 강철(4000)
            // 암반층 A(깊이 10~11)는 철, B(25~26)는 강철이 있어야 뚫리므로 깊이는 그 순서에 맞춘다.
            float woodSecs = PriceTable.PickaxePrice(PickaxeTier.Wood) / panning;
            float shallow = MiningPerSecond(5, PickaxeTier.Wood, out _, out _);
            float ironSecs = PriceTable.PickaxePrice(PickaxeTier.Iron) / shallow;
            float mid = MiningPerSecond(20, PickaxeTier.Iron, out _, out _);
            float steelSecs = PriceTable.PickaxePrice(PickaxeTier.Steel) / mid;
            float total = woodSecs + ironSecs + steelSecs;

            var sb = new StringBuilder("[검증] 곡괭이 구매까지 걸리는 순수 작업 시간 (이동/왕복 제외)"
                                       + System.Environment.NewLine);
            sb.AppendLine($"        나무   {PriceTable.PickaxePrice(PickaxeTier.Wood),5} / 사금 {panning:0.00}/초" +
                          $"          = {woodSecs,7:0}초 ({woodSecs / 60f:0.0}분)");
            sb.AppendLine($"        철     {PriceTable.PickaxePrice(PickaxeTier.Iron),5} / 깊이5 나무 {shallow:0.00}/초" +
                          $"   = {ironSecs,7:0}초 ({ironSecs / 60f:0.0}분)");
            sb.AppendLine($"        강철   {PriceTable.PickaxePrice(PickaxeTier.Steel),5} / 깊이20 철 {mid:0.00}/초" +
                          $"   = {steelSecs,7:0}초 ({steelSecs / 60f:0.0}분)");
            sb.AppendLine($"        합계                                        = {total,7:0}초 ({total / 60f:0.0}분)");

            float debtSecs = 10000f / MiningPerSecond(37, PickaxeTier.Steel, out _, out _);
            sb.AppendLine($"        참고: 부채 10,000 을 깊이 37 강철로 갚는 데 {debtSecs:0}초 ({debtSecs / 60f:0.0}분)");
            Debug.Log(sb.ToString());

            // SPEC 8장 검증 기준: 30분 안에 강철 곡괭이에 도달할 수 있어야 한다.
            Assert.Less(total, 30f * 60f,
                $"강철 곡괭이까지 {total / 60f:0.0}분이 걸린다. SPEC 8장 기준(30분)을 넘는다");
        }

        [Test]
        public void 광석_상대비가_SPEC_표와_같다()
        {
            int copper = PriceTable.SellPrice(ItemType.CopperOre);
            int iron = PriceTable.SellPrice(ItemType.IronOre);
            int gold = PriceTable.SellPrice(ItemType.GoldOre);
            int dust = PriceTable.SellPrice(ItemType.GoldDust);

            int rCopper = ItemDatabase.RelativeValue(ItemType.CopperOre);
            int rIron = ItemDatabase.RelativeValue(ItemType.IronOre);
            int rGold = ItemDatabase.RelativeValue(ItemType.GoldOre);

            Debug.Log($"[검증] 판매가 — 구리 {copper} / 철 {iron} / 금 {gold} / 사금 {dust}" +
                      System.Environment.NewLine +
                      $"        상대비 {rCopper}:{rIron}:{rGold} (SPEC 3장 표)" +
                      System.Environment.NewLine +
                      $"        판매가가 상대비를 그대로 따르는가: " +
                      $"철/구리 {iron / (float)copper:0.00} = {rIron / (float)rCopper:0.00}, " +
                      $"금/구리 {gold / (float)copper:0.00} = {rGold / (float)rCopper:0.00}");

            // 판매가는 상대비를 그대로 따라야 한다. 기준가를 바꿔도 비율은 유지된다.
            Assert.AreEqual(rIron / (float)rCopper, iron / (float)copper, 0.001f, "철/구리 비가 상대비와 다르다");
            Assert.AreEqual(rGold / (float)rCopper, gold / (float)copper, 0.001f, "금/구리 비가 상대비와 다르다");

            // SPEC 3장이 정한 값. 구리만 얕은 층 때문에 2 로 올렸고 철/금은 원래 값 그대로다.
            Assert.AreEqual(2, rCopper, "구리 상대 가치는 2 (얕은 층 수익을 겨냥해 1 에서 올렸다)");
            Assert.AreEqual(3, rIron, "철 상대 가치는 3");
            Assert.AreEqual(10, rGold, "금 상대 가치는 10");
            Assert.Greater(copper, dust, "구리가 사금보다 싸거나 같으면 광산에 들어갈 이유가 없다");
        }
    }
}
