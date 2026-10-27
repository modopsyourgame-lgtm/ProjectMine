using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>SPEC 4·6·7장 경제. 씬 없이 순수 클래스만 돌린다.</summary>
    public class EconomyTests
    {
        Inventory inventory;
        Finances finances;
        PickaxeRack rack;
        Shop shop;

        [SetUp]
        public void Setup()
        {
            inventory = new Inventory();
            finances = new Finances();
            rack = new PickaxeRack();
            shop = new Shop(inventory, finances, rack);
        }

        // --- 시작 상태 ---

        [Test]
        public void 시작_상태가_SPEC_7장과_같다()
        {
            Debug.Log($"[검증] 시작 상태: {finances}, 곡괭이 {rack}");
            Assert.AreEqual(0, finances.Money, "소지금은 0 이어야 한다");
            Assert.AreEqual(10000, finances.Debt, "광산 인수 대출 10,000");
            Assert.IsFalse(finances.IsBankrupt);
            Assert.IsFalse(rack.HasAny, "SPEC 1장 루프상 맨손으로 시작해야 한다");
        }

        [Test]
        public void 가격표가_SPEC_과_같다()
        {
            var sb = new StringBuilder("[검증] 가격표" + System.Environment.NewLine);
            sb.AppendLine($"        판매: 구리 {PriceTable.SellPrice(ItemType.CopperOre)} / " +
                          $"철 {PriceTable.SellPrice(ItemType.IronOre)} / " +
                          $"금 {PriceTable.SellPrice(ItemType.GoldOre)} / " +
                          $"사금 {PriceTable.SellPrice(ItemType.GoldDust)}");
            sb.AppendLine($"        곡괭이 구매: 나무 {PriceTable.PickaxePrice(PickaxeTier.Wood)} / " +
                          $"철 {PriceTable.PickaxePrice(PickaxeTier.Iron)} / " +
                          $"강철 {PriceTable.PickaxePrice(PickaxeTier.Steel)}");
            sb.AppendLine($"        곡괭이 판매(70%): 나무 {PriceTable.PickaxeResale(PickaxeTier.Wood)} / " +
                          $"철 {PriceTable.PickaxeResale(PickaxeTier.Iron)} / " +
                          $"강철 {PriceTable.PickaxeResale(PickaxeTier.Steel)}");
            Debug.Log(sb.ToString());

            // SPEC 4장 곡괭이 가격
            Assert.AreEqual(100, PriceTable.PickaxePrice(PickaxeTier.Wood));
            Assert.AreEqual(800, PriceTable.PickaxePrice(PickaxeTier.Iron));
            Assert.AreEqual(4000, PriceTable.PickaxePrice(PickaxeTier.Steel));

            // SPEC 7장 장비 판매가 = 구매가의 70%
            Assert.AreEqual(70, PriceTable.PickaxeResale(PickaxeTier.Wood));
            Assert.AreEqual(560, PriceTable.PickaxeResale(PickaxeTier.Iron));
            Assert.AreEqual(2800, PriceTable.PickaxeResale(PickaxeTier.Steel));

            // SPEC 6장 사금 개당 5
            Assert.AreEqual(5, PriceTable.SellPrice(ItemType.GoldDust));

            // SPEC 3장 상대비 2:3:10. 판매가가 상대 가치를 그대로 따라야 한다.
            // 비율을 여기에 다시 적으면 SPEC 이 바뀔 때마다 두 곳을 고쳐야 하므로
            // ItemDatabase 에서 읽어 온다. 값 자체는 BalanceTests 가 못 박는다.
            int copper = PriceTable.SellPrice(ItemType.CopperOre);
            int relCopper = ItemDatabase.RelativeValue(ItemType.CopperOre);
            Assert.AreEqual(copper * ItemDatabase.RelativeValue(ItemType.IronOre) / relCopper,
                            PriceTable.SellPrice(ItemType.IronOre));
            Assert.AreEqual(copper * ItemDatabase.RelativeValue(ItemType.GoldOre) / relCopper,
                            PriceTable.SellPrice(ItemType.GoldOre));
        }

        // --- 판매 ---

        [Test]
        public void 판매하면_인벤에서_정확히_빠지고_금액이_맞는다()
        {
            inventory.Add(ItemType.CopperOre, 40);
            inventory.Add(ItemType.IronOre, 7);
            inventory.Add(ItemType.GoldDust, 13);

            int expected = 40 * PriceTable.SellPrice(ItemType.CopperOre)
                         + 7 * PriceTable.SellPrice(ItemType.IronOre)
                         + 13 * PriceTable.SellPrice(ItemType.GoldDust);

            int payout = shop.SellEverything();

            Debug.Log($"[검증] 전부 판매: 구리 40 + 철 7 + 사금 13 → {payout:N0} (기대 {expected:N0})\n" +
                      $"        판매 후 인벤: {inventory}");

            Assert.AreEqual(expected, payout);
            Assert.AreEqual(expected, finances.Money);
            Assert.AreEqual(0, inventory.TotalCount(), "판매한 아이템이 인벤에 남아 있다");
        }

        [Test]
        public void 종류별로_따로_팔린다()
        {
            inventory.Add(ItemType.CopperOre, 10);
            inventory.Add(ItemType.GoldOre, 4);

            int copperPayout = shop.SellAll(ItemType.CopperOre);

            Assert.AreEqual(10 * PriceTable.SellPrice(ItemType.CopperOre), copperPayout);
            Assert.AreEqual(0, inventory.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(4, inventory.TotalCount(ItemType.GoldOre), "다른 종류가 같이 팔렸다");
        }

        [Test]
        public void 여러_칸에_걸친_스택도_정확히_빠진다()
        {
            inventory.Add(ItemType.CopperOre, 250);   // 100 + 100 + 50
            Assert.AreEqual(3, inventory.UsedSlots());

            int payout = shop.SellAll(ItemType.CopperOre);

            Debug.Log($"[검증] 250개(3칸) 판매 → {payout:N0}, 남은 칸 {inventory.UsedSlots()}");
            Assert.AreEqual(250 * PriceTable.SellPrice(ItemType.CopperOre), payout);
            Assert.AreEqual(0, inventory.UsedSlots());
        }

        // --- 구매 ---

        [Test]
        public void 돈이_모자라면_못_산다()
        {
            finances.Earn(99);
            Assert.IsFalse(shop.CanBuy(PickaxeTier.Wood));
            Assert.IsFalse(shop.BuyPickaxe(PickaxeTier.Wood));
            Assert.AreEqual(99, finances.Money, "실패했는데 돈이 빠졌다");
            Assert.IsFalse(rack.HasAny);
        }

        [Test]
        public void 곡괭이를_사면_돈이_빠지고_즉시_장착된다()
        {
            finances.Earn(1000);

            Assert.IsTrue(shop.BuyPickaxe(PickaxeTier.Wood));
            Assert.AreEqual(900, finances.Money);
            Assert.AreEqual(PickaxeTier.Wood, rack.Equipped);

            Assert.IsTrue(shop.BuyPickaxe(PickaxeTier.Iron));
            Assert.AreEqual(100, finances.Money);
            Assert.AreEqual(PickaxeTier.Iron, rack.Equipped, "산 곡괭이가 즉시 장착되지 않았다");

            Debug.Log($"[검증] 나무+철 구매 후: {finances}, {rack}");
        }

        [Test]
        public void 같은_곡괭이는_두_번_못_산다()
        {
            finances.Earn(1000);
            Assert.IsTrue(shop.BuyPickaxe(PickaxeTier.Wood));
            Assert.IsFalse(shop.CanBuy(PickaxeTier.Wood));
            Assert.IsFalse(shop.BuyPickaxe(PickaxeTier.Wood));
            Assert.AreEqual(900, finances.Money);
        }

        // --- 장비 판매 ---

        [Test]
        public void 장비를_팔면_구매가의_70퍼센트를_받는다()
        {
            finances.Earn(5000);
            shop.BuyPickaxe(PickaxeTier.Wood);
            shop.BuyPickaxe(PickaxeTier.Iron);
            int before = finances.Money;

            int payout = shop.SellPickaxe(PickaxeTier.Iron);

            Debug.Log($"[검증] 철 곡괭이 판매: {payout} (구매가 800 의 70% = 560), " +
                      $"장착이 {rack} 으로 내려감");

            Assert.AreEqual(560, payout);
            Assert.AreEqual(before + 560, finances.Money);
            Assert.IsFalse(rack.Owns(PickaxeTier.Iron));
            Assert.AreEqual(PickaxeTier.Wood, rack.Equipped, "팔고 나면 남은 것 중 최상위가 장착돼야 한다");
        }

        [Test]
        public void 마지막_곡괭이를_팔면_맨손이_된다()
        {
            finances.Earn(200);
            shop.BuyPickaxe(PickaxeTier.Wood);
            shop.SellPickaxe(PickaxeTier.Wood);

            Assert.IsFalse(rack.HasAny);
            Assert.IsNull(rack.Equipped);
        }

        // --- 대출 상환 ---

        [Test]
        public void 원하는_금액만큼_상환된다()
        {
            finances.Earn(3000);

            Assert.AreEqual(1000, shop.Repay(1000));
            Assert.AreEqual(2000, finances.Money);
            Assert.AreEqual(9000, finances.Debt);

            Debug.Log($"[검증] 1,000 상환 후: {finances}");
        }

        [Test]
        public void 소지금보다_많이는_못_갚는다()
        {
            finances.Earn(500);
            Assert.AreEqual(500, shop.Repay(9999));
            Assert.AreEqual(0, finances.Money);
            Assert.AreEqual(9500, finances.Debt);
        }

        [Test]
        public void 남은_부채보다_많이_내면_남는_돈은_돌아온다()
        {
            finances.Earn(20000);
            int paid = shop.RepayAll();

            Debug.Log($"[검증] 전액 상환: {paid:N0} 지불 → {finances}");
            Assert.AreEqual(10000, paid);
            Assert.AreEqual(10000, finances.Money, "부채보다 많이 빠져나갔다");
            Assert.AreEqual(0, finances.Debt);
            Assert.IsTrue(finances.IsDebtCleared);
        }

        // --- 기한 / 파산 ---

        [Test]
        public void 기한_만료시_부채가_남아_있으면_파산한다()
        {
            finances.NotifyTermExpired();

            Debug.Log($"[검증] 기한 만료 (부채 {finances.Debt:N0} 남음): 파산={finances.IsBankrupt}");
            Assert.IsTrue(finances.IsBankrupt);
        }

        [Test]
        public void 기한_만료여도_부채를_다_갚았으면_파산이_아니다()
        {
            finances.Earn(10000);
            shop.RepayAll();
            finances.NotifyTermExpired();

            Debug.Log($"[검증] 기한 만료 + 부채 0: 파산={finances.IsBankrupt}, 클리어={finances.IsDebtCleared}");
            Assert.IsFalse(finances.IsBankrupt);
            Assert.IsTrue(finances.IsDebtCleared);
        }

        // --- 광산 입구 확장 (상점 별도 행: 콜백으로 월드와 이어진다) ---

        /// <summary>월드 쪽 스텁: 입구 단계 · 거부 사유 · 호출 기록. Shop 은 World 를 모르므로 콜백만으로 시험한다.</summary>
        sealed class EntranceStub
        {
            public int Stage = 1;
            public string Block;                 // 월드가 거부하는 사유 (null = 허용)
            public int PreviewCalls, ExpandCalls;

            public void Wire(Shop s)
            {
                s.EntranceStage = () => Stage;
                s.EntranceBlockReason = stage => { PreviewCalls++; return Block; };
                s.ExpandEntrance = stage =>
                {
                    ExpandCalls++;
                    if (Block != null) return Block;
                    Stage = stage;   // 월드가 파고 단계를 올린다
                    return null;
                };
            }
        }

        [Test]
        public void 콜백_없이_만든_상점은_입구가_1단계고_아무것도_못_산다()
        {
            finances.Earn(100000);
            Assert.AreEqual(1, shop.CurrentEntranceStage);
            Assert.AreEqual(2, shop.NextEntranceStage);

            bool ok = shop.TryBuyEntrance(out string reason);
            Debug.Log($"[검증] 콜백 없는 상점의 입구 구매: {ok} — \"{reason}\", 소지금 {finances.Money:N0}");
            Assert.IsFalse(ok);
            Assert.AreEqual(Shop.EntranceUnavailable, reason);
            Assert.AreEqual(100000, finances.Money, "살 수 없었는데 돈이 빠졌다");
            Assert.AreEqual(Shop.EntranceUnavailable, shop.EntranceBuyBlock(2));
            Assert.IsFalse(shop.CanBuyEntrance(2));
            Assert.DoesNotThrow(() => shop.NotifyEntranceChanged(), "듣는 쪽이 없어도 알림은 안전해야 한다");
        }

        [Test]
        public void 입구_구매는_돈을_먼저_보고_월드가_거부하면_돈이_안_빠진다()
        {
            var stub = new EntranceStub();
            stub.Wire(shop);

            // 돈 부족: 월드는 실행은 물론 미리보기도 안 불린다 (상점이 돈을 확인한 뒤에야 월드에 묻는다)
            finances.Earn(EntranceStages.Price(2) - 1);
            Assert.IsFalse(shop.TryBuyEntrance(out string reason));
            Assert.AreEqual(Shop.EntranceNoMoney, reason);
            Assert.AreEqual(0, stub.ExpandCalls, "돈이 모자란데 월드가 불렸다");
            Assert.AreEqual(0, stub.PreviewCalls);
            Assert.AreEqual(Shop.EntranceNoMoney, shop.EntranceBuyBlock(2));

            // 돈은 되는데 월드가 거부: 사유가 그대로 오고 돈은 안 빠진다
            finances.Earn(1);
            stub.Block = "상자가 있어서 입구를 넓힐 수 없다 (칸 16, -2, 31)";
            int before = finances.Money;
            Assert.AreEqual(stub.Block, shop.EntranceBuyBlock(2), "미리보기 사유가 월드 사유가 아니다");
            Assert.IsFalse(shop.TryBuyEntrance(out reason));
            Debug.Log($"[검증] 월드 거부 → 입구 구매: \"{reason}\", 소지금 {before:N0} → {finances.Money:N0}, 월드 실행 호출 {stub.ExpandCalls}번");
            Assert.AreEqual(stub.Block, reason);
            Assert.AreEqual(before, finances.Money, "월드가 거부했는데 돈이 빠졌다");
            Assert.AreEqual(1, stub.Stage);

            // 월드가 허용하면 그때 차감한다
            stub.Block = null;
            Assert.IsTrue(shop.TryBuyEntrance(out reason), reason);
            Assert.IsNull(reason);
            Assert.AreEqual(before - EntranceStages.Price(2), finances.Money);
            Assert.AreEqual(2, stub.Stage);
        }

        [Test]
        public void 입구는_다음_단계만_살_수_있고_산_단계는_보유_중이다()
        {
            var stub = new EntranceStub();
            stub.Wire(shop);
            finances.Earn(100000);

            // 1단계에서 3단계는 못 산다 (앞 단계 필요) — 월드는 안 불린다
            Assert.AreEqual(Shop.EntranceNeedsPrevious, shop.EntranceBuyBlock(3));
            Assert.IsFalse(shop.TryBuyEntrance(3, out string reason));
            Assert.AreEqual(Shop.EntranceNeedsPrevious, reason);
            Assert.AreEqual(0, stub.ExpandCalls);
            Assert.AreEqual(100000, finances.Money);

            Assert.IsTrue(shop.TryBuyEntrance(2, out reason), reason);
            Assert.AreEqual(Shop.EntranceOwned, shop.EntranceBuyBlock(2));
            Assert.IsFalse(shop.TryBuyEntrance(2, out reason), "산 단계를 또 샀다");
            Assert.AreEqual(Shop.EntranceOwned, reason);
            Assert.AreEqual(100000 - EntranceStages.Price(2), finances.Money, "보유 중인데 또 차감됐다");

            Assert.AreEqual(3, shop.NextEntranceStage);
            Assert.IsTrue(shop.TryBuyEntrance(out reason), reason);   // 짧은 길 = 다음 단계
            Assert.AreEqual(3, stub.Stage);
            Assert.AreEqual(0, shop.NextEntranceStage, "마지막 단계까지 샀는데 다음 단계가 남았다");
            Assert.AreEqual(100000 - EntranceStages.Price(2) - EntranceStages.Price(3), finances.Money);

            Assert.IsFalse(shop.TryBuyEntrance(out reason), "마지막 단계 뒤에 더 샀다");
            Assert.AreEqual(Shop.EntranceUnavailable, reason);
            Assert.IsFalse(shop.TryBuyEntrance(1, out reason), "1단계(처음부터 갖고 있다)를 샀다");
            Assert.IsFalse(shop.TryBuyEntrance(4, out reason), "범위 밖 단계를 샀다");
        }

        [Test]
        public void 입구를_사거나_치트가_팠다고_알리면_듣는_쪽이_불린다()
        {
            var stub = new EntranceStub();
            stub.Wire(shop);
            finances.Earn(100000);
            int heard = 0;
            shop.EntranceChanged += () => heard++;

            shop.TryBuyEntrance(out _);
            Assert.AreEqual(1, heard, "구매가 성공했는데 알림이 안 갔다");

            stub.Block = "광맥이 있어서 입구를 넓힐 수 없다";
            shop.TryBuyEntrance(out _);
            Assert.AreEqual(1, heard, "거부됐는데 알림이 갔다");

            shop.NotifyEntranceChanged();   // 치트가 판 경우
            Assert.AreEqual(2, heard);
        }

        [Test]
        public void 입구_가격은_카탈로그_상품이_아니라_PriceTable_한_곳이다()
        {
            Assert.AreEqual(PriceTable.EntranceStage2Price, Shop.EntrancePrice(2));
            Assert.AreEqual(PriceTable.EntranceStage3Price, Shop.EntrancePrice(3));
            Assert.AreEqual(0, Shop.EntrancePrice(1), "1단계는 처음부터 갖고 있다");
            foreach (var good in ShopCatalog.All)
                Assert.IsFalse(good.Kind.ToString().Contains("Entrance"), $"입구 확장이 카탈로그({good.Id})에 들어갔다 — 인벤 아이템이 아니라 별도 행이다");
        }

        // --- 게임 내 시간 ---

        [Test]
        public void 게임_내_시간이_SPEC_7장과_같다()
        {
            Assert.AreEqual(300f, GameClock.RealSecondsPerDay, "실시간 5분 = 게임 1일");
            Assert.AreEqual(60, GameClock.DaysPerYear);
            Assert.AreEqual(180, GameClock.LoanTermDays, "상환 기한 3년 = 180일");

            var sb = new StringBuilder("[검증] 기한 표기" + System.Environment.NewLine);
            foreach (int days in new[] { 180, 140, 60, 20, 5, 1, 0 })
                sb.AppendLine($"        남은 {days,3}일 → \"{GameClock.FormatTerm(days)}\"");
            Debug.Log(sb.ToString());

            Assert.AreEqual("3년", GameClock.FormatTerm(180));
            Assert.AreEqual("2년 4개월", GameClock.FormatTerm(140));   // SPEC 7장 예시 표기
            Assert.AreEqual("1년", GameClock.FormatTerm(60));
            Assert.AreEqual("4개월", GameClock.FormatTerm(20));
            Assert.AreEqual("기한 만료", GameClock.FormatTerm(0));
        }
    }
}
