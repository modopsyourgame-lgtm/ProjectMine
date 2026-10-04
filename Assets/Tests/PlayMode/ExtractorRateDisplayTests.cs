using System.Collections;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 추출기 패널의 행 구성과 산출 속도 표시.
    ///
    /// 행: 그 추출기가 내는 광종 하나뿐이다. 나머지 셋은 영원히 0이고
    /// "전부 가져오기" 를 눌러도 아무 일이 없어서, 있으면 오히려 헷갈린다.
    ///
    /// 속도: 시간당 산출과 가득 차기까지 남은 시간을 헤더에 띄운다.
    /// 숫자는 전부 ExtractorSpec.ItemsPerSecond 에서 계산한다 — 어디에도 다시 적지 않는다.
    /// </summary>
    public class ExtractorRateDisplayTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;      // 프레임마다 차오르면 숫자가 흔들린다
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        /// <summary>실제 게임 경로로 연다. 테스트가 UI 를 직접 Bind 하면 배선 실수를 못 잡는다.</summary>
        Extractor OpenExtractorOn(BlockType vein, ExtractorTier tier, int contents)
        {
            var yard = bootstrap.Yard;
            var origin = new Vector3Int(4, WorldSettings.YOfDepth(30), 4);
            var cell = Extractor.CellOf(origin);   // 추출기 칸을 파낸다 — 고체면 설치가 거부된다 (가짜 광맥: 바닥은 그냥 돌이라 비우면 평평하고 단단하다)
            CellStage.ClearCell(bootstrap.World, cell);
            bootstrap.Inventory.Add(ItemDatabase.ItemOf(tier), 1);
            var e = yard.InstallExtractor(origin, vein, tier);
            Assert.IsTrue(e != null, $"{vein} 에 추출기를 설치하지 못했다");
            if (contents > 0) e.Inventory.Add(e.Produced, contents);

            bootstrap.Interactor.SetMachineOpen(
                true, e.Inventory, ExtractorSpec.DisplayName(e.Tier), allowPut: false,
                visibleItems: new[] { e.Produced },
                status: () => $"{ExtractorSpec.RateText(e.Tier)}   " +
                              $"{ExtractorSpec.FillText(e.Tier, e.Inventory.TotalCount())}");
            return e;
        }

        [UnityTest]
        public IEnumerator 추출기_패널은_산출_광종_한_행만_그린다()
        {
            var view = bootstrap.MachineView;
            var cases = new (BlockType vein, ItemType expected)[]
            {
                (BlockType.CopperVein, ItemType.CopperOre),
                (BlockType.IronVein, ItemType.IronOre),
                (BlockType.GoldVein, ItemType.GoldOre),
            };

            var sb = new StringBuilder("[검증] 추출기 패널 행 구성 (광맥별)" + System.Environment.NewLine);
            sb.AppendLine("        광맥          행 수  버튼 수  보이는 행     패널 높이");

            foreach (var (vein, expected) in cases)
            {
                var e = OpenExtractorOn(vein, ExtractorTier.Portable, 0);
                yield return null;

                sb.AppendLine($"        {vein,-12} {view.RowCount,4}  {view.ButtonCount,6}  " +
                              $"{ItemDatabase.DisplayName(view.VisibleItems[0]),-10} {view.PanelSize.y,8:0}");

                Assert.AreEqual(1, view.RowCount, $"{vein} 인데 행이 하나가 아니다");
                Assert.AreEqual(1, view.ButtonCount, $"{vein} 인데 버튼이 하나가 아니다");
                Assert.AreEqual(1, view.VisibleItems.Length);
                Assert.AreEqual(expected, view.VisibleItems[0], $"{vein} 인데 다른 광종 행이 뜬다");
                Assert.IsNotNull(view.TakeAllButton(expected), "산출 광종의 가져오기 버튼이 없다");

                foreach (var other in StorageView.AllItems)
                {
                    if (other == expected) continue;
                    Assert.IsNull(view.TakeAllButton(other), $"{other} 행이 남아 있다");
                }

                bootstrap.Interactor.SetMachineOpen(false, null);
                bootstrap.Yard.RemoveExtractor(e);
                yield return null;
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 패널_높이가_행_수를_따라간다()
        {
            var view = bootstrap.MachineView;

            OpenExtractorOn(BlockType.CopperVein, ExtractorTier.Portable, 0);
            yield return null;
            float oneRow = view.PanelSize.y;
            int oneRowCount = view.RowCount;

            bootstrap.Interactor.SetMachineOpen(false, null);
            var box = new Inventory(Inventory.MinecartSlotCount);
            bootstrap.Interactor.SetMachineOpen(true, box, "상자");
            yield return null;
            float fourRows = view.PanelSize.y;
            int fourRowCount = view.RowCount;

            float perRow = (fourRows - oneRow) / (fourRowCount - oneRowCount);
            Debug.Log($"[검증] 패널 높이 vs 행 수\n" +
                      $"        추출기 {oneRowCount}행 → {oneRow:0}px\n" +
                      $"        상자   {fourRowCount}행 → {fourRows:0}px\n" +
                      $"        행 하나당 {perRow:0}px — 빈 칸이 남지 않는다");

            Assert.AreEqual(1, oneRowCount);
            Assert.AreEqual(6, fourRowCount, "2e-1: 다이아몬드·에메랄드가 늘어 4행이 아니라 6행이다");
            Assert.Less(oneRow, fourRows, "행이 줄었는데 패널 높이가 그대로다");
            Assert.AreEqual(34f, perRow, 0.01f, "높이 차이가 행 높이와 맞지 않는다 — 빈 칸이 남는다");
        }

        [UnityTest]
        public IEnumerator 상자와_수레는_여섯_행을_그대로_유지한다()
        {
            var cart = bootstrap.CartView;
            cart.Open();
            yield return null;

            var view = bootstrap.MachineView;
            var box = new Inventory(Inventory.MinecartSlotCount);
            bootstrap.Interactor.SetMachineOpen(true, box, "상자");
            yield return null;

            Debug.Log($"[검증] 여러 종류를 담는 컨테이너는 6행 유지(2e-1: 다이아몬드·에메랄드 추가)\n" +
                      $"        광산수레 {cart.RowCount}행 / 버튼 {cart.ButtonCount}개, 높이 {cart.PanelSize.y:0}px\n" +
                      $"        상자     {view.RowCount}행 / 버튼 {view.ButtonCount}개, 높이 {view.PanelSize.y:0}px");

            Assert.AreEqual(6, cart.RowCount, "수레 행이 줄었다");
            Assert.AreEqual(24, cart.ButtonCount, "수레 버튼이 줄었다");
            Assert.AreEqual(6, view.RowCount, "상자 행이 줄었다");
            Assert.AreEqual(24, view.ButtonCount, "상자 버튼이 줄었다");
        }

        [UnityTest]
        public IEnumerator 시간당_표시값이_실제_산출_속도와_일치한다()
        {
            var expected = new (ExtractorTier tier, int perHour, int fillMinutes)[]
            {
                (ExtractorTier.Portable, 180, 33),
                (ExtractorTier.Fixed, 252, 24),
                (ExtractorTier.Large, 360, 17),
            };

            var sb = new StringBuilder("[검증] 시간당 산출 표시" + System.Environment.NewLine);
            sb.AppendLine("        티어        초당    시간당(계산)  표시 문구");
            foreach (var (tier, perHour, fillMinutes) in expected)
            {
                float rate = ExtractorSpec.ItemsPerSecond(tier);
                sb.AppendLine($"        {ExtractorSpec.DisplayName(tier),-10} {rate:0.000} " +
                              $"{ExtractorSpec.ItemsPerHour(tier),10:0}   " +
                              $"\"{ExtractorSpec.RateText(tier)}  {ExtractorSpec.ShopFillText(tier)}\"");

                Assert.AreEqual(rate * 3600f, ExtractorSpec.ItemsPerHour(tier), 0.01f);
                Assert.AreEqual(perHour, Mathf.RoundToInt(ExtractorSpec.ItemsPerHour(tier)),
                                $"{tier} 시간당 산출이 다르다");
                Assert.AreEqual($"시간당 {perHour}개", ExtractorSpec.RateText(tier));
                Assert.AreEqual(fillMinutes, ExtractorSpec.MinutesToFill(tier, 0),
                                $"{tier} 빈 통을 채우는 시간이 다르다");
                Assert.AreEqual($"가득 {fillMinutes}분", ExtractorSpec.ShopFillText(tier));
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 남은_시간이_잔여량을_따라_줄어든다()
        {
            var sb = new StringBuilder("[검증] 잔여량별 남은 시간 (휴대용 0.05개/초)"
                                       + System.Environment.NewLine);
            sb.AppendLine("        담긴 개수  남은 개수   남은 초    표시 문구");

            var rows = new (int current, int minutes)[] { (0, 33), (50, 17), (99, 0), (100, 0) };
            foreach (var (current, minutes) in rows)
            {
                float seconds = ExtractorSpec.SecondsToFill(ExtractorTier.Portable, current);
                sb.AppendLine($"        {current,8}  {ExtractorSpec.Capacity - current,8}  {seconds,8:0}  " +
                              $"\"{ExtractorSpec.FillText(ExtractorTier.Portable, current)}\"");
                Assert.AreEqual(minutes, ExtractorSpec.MinutesToFill(ExtractorTier.Portable, current),
                                $"{current}개 담겼을 때 남은 시간이 다르다");
            }
            Debug.Log(sb.ToString());

            // 0개 = 33분, 50개 = 17분 (사용자가 지정한 값)
            Assert.AreEqual("가득 차기까지 33분", ExtractorSpec.FillText(ExtractorTier.Portable, 0));
            Assert.AreEqual("가득 차기까지 17분", ExtractorSpec.FillText(ExtractorTier.Portable, 50));

            // 1분도 안 남았는데 "0분" 이라고 쓰면 멈춘 것처럼 읽힌다
            StringAssert.Contains("1분 미만", ExtractorSpec.FillText(ExtractorTier.Portable, 99));

            // 가득이면 남은 시간이 아니라 멈췄다는 사실을 알려야 한다
            StringAssert.Contains("가득 참", ExtractorSpec.FillText(ExtractorTier.Portable, 100));
            Assert.AreEqual(0f, ExtractorSpec.SecondsToFill(ExtractorTier.Portable, 100));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기_헤더에_속도와_남은_시간이_나온다()
        {
            var view = bootstrap.MachineView;
            var e = OpenExtractorOn(BlockType.GoldVein, ExtractorTier.Portable, 0);
            yield return null;
            string empty = view.HeaderText;

            // 델리게이트라 다시 그리면 값이 따라온다 — 차오르는 동안 남은 시간이 줄어야 한다.
            e.Inventory.Add(e.Produced, 50);
            view.Refresh();
            yield return null;
            string half = view.HeaderText;

            e.Inventory.Add(e.Produced, 50);
            view.Refresh();
            yield return null;
            string full = view.HeaderText;

            Debug.Log($"[검증] 추출기 헤더\n" +
                      $"          0개: \"{empty}\"\n" +
                      $"         50개: \"{half}\"\n" +
                      $"        100개: \"{full}\"");

            StringAssert.Contains("시간당 180개", empty, "시간당 산출이 안 나온다");
            StringAssert.Contains("가득 차기까지 33분", empty);
            StringAssert.Contains("가득 차기까지 17분", half, "담긴 만큼 줄지 않는다");
            StringAssert.Contains("가득 참", full);

            // 1칸짜리에 "(0/1칸)" 은 아무것도 안 알려준다
            StringAssert.DoesNotContain("칸)", empty, "1칸짜리인데 칸 수를 보여준다");
        }

        [UnityTest]
        public IEnumerator 초당_값을_바꾸면_표시도_따라온다()
        {
            // 하드코딩이 아닌지 확인하는 유일한 방법은 원본을 바꿔 보는 것이다.
            // ExtractorSpec 은 상수라 못 바꾸므로, 표시 함수가 실제로
            // ItemsPerSecond 에서 계산되는지를 항등식으로 검사한다.
            var sb = new StringBuilder("[검증] 표시값이 초당 값에서 계산되는가" + System.Environment.NewLine);
            foreach (var tier in new[] { ExtractorTier.Portable, ExtractorTier.Fixed, ExtractorTier.Large })
            {
                float rate = ExtractorSpec.ItemsPerSecond(tier);
                int derivedHour = Mathf.RoundToInt(rate * 3600f);
                int derivedFill = Mathf.RoundToInt(ExtractorSpec.Capacity / rate / 60f);
                int derivedHalf = Mathf.RoundToInt(ExtractorSpec.Capacity / 2f / rate / 60f);

                sb.AppendLine($"        {ExtractorSpec.DisplayName(tier),-10} 초당 {rate:0.000} → " +
                              $"시간당 {derivedHour} / 빈통 {derivedFill}분 / 절반 {derivedHalf}분");

                StringAssert.Contains(derivedHour.ToString(), ExtractorSpec.RateText(tier),
                                      $"{tier} 시간당 표시가 초당 값에서 안 나온다");
                StringAssert.Contains(derivedFill.ToString(), ExtractorSpec.ShopFillText(tier));
                StringAssert.Contains(derivedHalf.ToString(),
                                      ExtractorSpec.FillText(tier, ExtractorSpec.Capacity / 2));
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상점_추출기_행에_속도가_나오고_폭_안에_들어간다()
        {
            // 가장 긴 상태 문구("보유 12개")까지 나오게 해 놓고 잰다.
            // "미보유" 만 띄운 채로 재면 실제로 가장 빠듯한 경우를 못 본다.
            bootstrap.Finances.Earn(100000);
            foreach (var tier in new[] { ExtractorTier.Portable, ExtractorTier.Fixed, ExtractorTier.Large })
                bootstrap.Inventory.Add(ItemDatabase.ItemOf(tier), 12);
            bootstrap.Inventory.Add(ItemType.StorageBox, 12);
            bootstrap.Pickaxes.Add(PickaxeTier.Iron);

            var shop = bootstrap.ShopView;
            shop.Open();
            shop.Refresh();
            yield return null;

            var sb = new StringBuilder("[검증] 상점 행 문구와 폭" + System.Environment.NewLine);
            sb.AppendLine("        문구                                                       글자폭    칸 폭   여유");

            float tightest = float.MaxValue;
            foreach (var good in ShopCatalog.All)
            {
                Text label = shop.GoodLabelOf(good);
                Assert.IsNotNull(label, $"{good.Id} 행이 없다");

                float boxWidth = ((RectTransform)label.transform).rect.width;
                float margin = boxWidth - label.preferredWidth;
                sb.AppendLine($"        {label.text,-56} {label.preferredWidth,7:0.0} {boxWidth,8:0} {margin,7:0.0}");
                tightest = Mathf.Min(tightest, margin);

                Assert.LessOrEqual(label.preferredWidth, boxWidth,
                                   $"\"{label.text}\" 가 칸 폭을 넘어 구매 버튼 밑으로 흘러 들어간다");
            }
            sb.AppendLine($"        가장 빠듯한 행의 여유 {tightest:0.0}px");
            Debug.Log(sb.ToString());

            foreach (var tier in new[] { ExtractorTier.Portable, ExtractorTier.Fixed, ExtractorTier.Large })
            {
                string row = shop.RowTextOf(new ShopGood(ShopGoodKind.Extractor, (int)tier));
                StringAssert.Contains(ExtractorSpec.RateText(tier), row, $"{tier} 행에 시간당 산출이 없다");
                StringAssert.Contains(ExtractorSpec.ShopFillText(tier), row, $"{tier} 행에 가득 시간이 없다");
                StringAssert.Contains(PriceTable.ExtractorPrice(tier).ToString("N0"), row);
            }
        }
    }
}
