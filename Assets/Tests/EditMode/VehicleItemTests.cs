using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 차량(3단계 ATV + 4단계 소형·대형 트럭) 아이템·상점 카탈로그·세이브 형식의 **순수 규칙** — 씬 없이 확인할 수 있는 것만. 세 종류 모두 같은 방식으로 등록돼 있다.
    ///  - 아이템: 값 61·62·63 은 세이브 값이라 고정(VehicleKind 순서), 다른 아이템과 안 겹침, ItemOf(Placeable)/TryGetPlaceable 왕복, 이름·약자 충돌 없음
    ///  - 설치물 카탈로그: Placeable.Id 가 변종마다 다르다(키 충돌 방지), 종류가 default(상자)로 새지 않는다
    ///  - 상점 카탈로그: ShopGood.Id 충돌 없음, 가격은 VehicleSpec/PriceTable 단일 출처(2,500 / 6,000 / 12,000), "보유 중"(비중첩), 구획 "차량"
    ///  - Shop 순수 규칙: 콜백 없이도 null 에 안전, 설치된 차량이 "보유 중" 에 든다, 판매는 인벤에 든 것만, 세 종류가 서로의 보유 여부에 영향을 주지 않는다
    ///  - 세이브 형식: VehicleSave 가 JSON 왕복으로 그대로 남는다 (필드 이름 tier/facing/filterItem 을 안 쓴다), 세 대(칸 수 15/50/100)도 마찬가지
    /// 실제 상점 UI·판매 합산·세이브 왕복은 PlayMode 의 VehicleShopTests / VehicleSaveTests.
    /// </summary>
    public class VehicleItemTests
    {
        // ── 아이템 ──────────────────────────────────────────────────────

        /// <summary>세 종류와 그 아이템 값 — 값은 세이브 값(InventorySave.slotTypes 가 (int) 로 그대로 쓴다)이라 바뀌면 옛 파일이 다른 물건이 된다. VehicleKind 순서 = 61 + kind.</summary>
        static readonly (VehicleKind kind, ItemType item, int value)[] Vehicles =
        {
            (VehicleKind.Atv, ItemType.Atv, 61),
            (VehicleKind.SmallTruck, ItemType.SmallTruck, 62),
            (VehicleKind.LargeTruck, ItemType.LargeTruck, 63),
        };

        [Test]
        public void 차량_아이템_값은_세이브_값이라_61_62_63으로_고정이고_다른_아이템과_겹치지_않는다()
        {
            Assert.AreEqual(60, (int)ItemType.Minecart, "기존 값이 바뀌었다 — 수레 60");

            var seen = new HashSet<int>();
            foreach (var item in ItemDatabase.AllItems)
                Assert.IsTrue(seen.Add((int)item), $"{item} 의 값 {(int)item} 이 다른 아이템과 겹친다");

            foreach (var (kind, item, value) in Vehicles)
            {
                Assert.AreEqual(value, (int)item, $"{kind} 아이템 값이 바뀌었다 — 세이브가 (int) 로 그대로 쓴다");
                Assert.AreEqual(61 + (int)kind, (int)item, $"{kind}: 아이템 값은 61 + VehicleKind 이다");
                Assert.IsTrue(seen.Contains(value), $"{kind}({value}) 가 AllItems 에 없다");
                Assert.IsTrue(ItemDatabase.IsVehicle(item), $"{item} 가 차량 아이템으로 안 잡힌다");
                Assert.IsFalse(ItemDatabase.IsOre(item), $"{item}: 차량은 광석이 아니다 — 상점 일괄 판매에 끼면 장비가 0원에 사라진다");
                CollectionAssert.DoesNotContain(ItemDatabase.Ores, item);
                Assert.AreEqual(0, ProjectMine.Economy.PriceTable.SellPrice(item), $"{item}: 차량은 광석 판매가가 없다 (70% 재판매는 장비 경로)");
            }
            Assert.AreEqual(VehicleSpec.KindCount, Vehicles.Length, "무대: 테스트 표가 VehicleKind 전부를 덮어야 한다");

            // 64 는 아직 아무도 안 쓴다 — 차량 묶음의 끝(61~63) 바로 다음이 다른 아이템에 가로채여 차량으로 읽히지 않는다.
            Assert.IsFalse(seen.Contains(64), "64 는 비어 있어야 한다");
            Assert.IsFalse(ItemDatabase.IsVehicle((ItemType)64));
            Assert.IsFalse(ItemDatabase.IsVehicle((ItemType)60), "수레(60)는 차량이 아니다");
            Assert.IsFalse(ItemDatabase.IsVehicle(ItemType.Minecart));
            Assert.IsFalse(ItemDatabase.IsVehicle(ItemType.None));
        }

        [TestCase(VehicleKind.Atv)]
        [TestCase(VehicleKind.SmallTruck)]
        [TestCase(VehicleKind.LargeTruck)]
        public void 아이템과_설치물과_차량_종류가_서로_정확히_대응한다(VehicleKind expectedKind)
        {
            ItemType item = ItemDatabase.ItemOf(expectedKind);
            Assert.AreNotEqual(ItemType.None, item, $"{expectedKind} 의 인벤 아이템이 없다");
            Assert.AreEqual(61 + (int)expectedKind, (int)item);
            Assert.IsTrue(ItemDatabase.IsPlaceable(item), $"{expectedKind} 가 설치물 아이템으로 안 잡힌다");

            Assert.IsTrue(ItemDatabase.TryGetPlaceable(item, out var placeable));
            Assert.AreEqual(PlaceableKind.Vehicle, placeable.Kind, "차량이 default(상자)로 샜다 — 핫바에서 Q 가 상자를 놓게 된다");
            Assert.AreEqual((int)expectedKind, placeable.Variant);
            Assert.AreEqual(item, ItemDatabase.ItemOf(placeable), "왕복 변환이 어긋난다");
            Assert.IsTrue(PlaceableCatalog.Contains(placeable), $"PlaceableCatalog 에 {expectedKind} 가 없다");

            Assert.IsTrue(ItemDatabase.TryGetVehicle(item, out var kind));
            Assert.AreEqual(expectedKind, kind);
            Assert.AreEqual(item, ItemDatabase.ItemOf(kind));

            // 다른 차량 아이템과 뒤섞이지 않는다 (한 종류의 아이템이 다른 종류로 읽히면 소형 트럭을 놓았는데 대형이 나온다).
            foreach (var (otherKind, otherItem, _) in Vehicles)
            {
                if (otherKind == expectedKind) continue;
                Assert.IsTrue(ItemDatabase.TryGetVehicle(otherItem, out var other));
                Assert.AreNotEqual(kind, other, $"{item} 와 {otherItem} 가 같은 종류로 읽힌다");
            }

            // 차량이 아닌 아이템은 차량으로 안 읽힌다.
            foreach (var other in ItemDatabase.AllItems)
            {
                if (ItemDatabase.IsVehicle(other)) continue;
                Assert.IsFalse(ItemDatabase.TryGetVehicle(other, out _), $"{other} 가 차량으로 읽힌다");
                if (ItemDatabase.TryGetPlaceable(other, out var p))
                    Assert.AreNotEqual(PlaceableKind.Vehicle, p.Kind, $"{other} 가 차량 설치물로 읽힌다");
            }
        }

        [Test]
        public void 범위_밖_종류와_차량이_아닌_값은_None_이고_상자로_뭉개지지_않는다()
        {
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf((VehicleKind)3), "종류 3 은 아직 없다 — 아무것도 아님으로 돌려 호출부가 거부하게 한다");
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf((VehicleKind)9), "범위 밖 종류는 아무것도 아님으로 돌려 호출부가 거부하게 한다");
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf((VehicleKind)(-1)));
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf(new Placeable(PlaceableKind.Vehicle, 9)));

            Assert.IsFalse(ItemDatabase.TryGetVehicle((ItemType)64, out _));
            Assert.IsFalse(ItemDatabase.TryGetVehicle(ItemType.None, out _));
            Assert.IsFalse(ItemDatabase.TryGetPlaceable((ItemType)64, out _), "64 는 비어 있다 — 설치물로 읽히면 안 된다");
            Assert.IsFalse(ItemDatabase.IsPlaceable((ItemType)64));
            Assert.IsFalse(ItemDatabase.IsPlaceable((ItemType)59));
        }

        [Test]
        public void 이름과_약자가_다른_아이템과_겹치지_않고_명세와_같다()
        {
            foreach (var (kind, item, _) in Vehicles)
            {
                Assert.AreEqual(VehicleSpec.DisplayName(kind), ItemDatabase.DisplayName(item), $"{kind}: 이름의 출처는 VehicleSpec 하나");
                Assert.AreEqual(VehicleSpec.ShortName(kind), ItemDatabase.ShortName(item), $"{kind}: 약자의 출처는 VehicleSpec 하나");
                Assert.IsNotEmpty(ItemDatabase.ShortName(item), $"{kind}: 핫바 칸 글자(아이콘 대용)가 비었다");
                Assert.LessOrEqual(ItemDatabase.ShortName(item).Length, 4, $"{kind}: 핫바 칸 폭에 맞는 짧은 약자여야 한다 (기존 최장 약자 \"↱|정밀우\" 4자)");
            }
            Assert.AreEqual("ATV", ItemDatabase.DisplayName(ItemType.Atv));
            Assert.AreEqual("소형 트럭", ItemDatabase.DisplayName(ItemType.SmallTruck));
            Assert.AreEqual("대형 트럭", ItemDatabase.DisplayName(ItemType.LargeTruck));
            Assert.AreEqual("소트럭", ItemDatabase.ShortName(ItemType.SmallTruck));
            Assert.AreEqual("대트럭", ItemDatabase.ShortName(ItemType.LargeTruck));

            var names = new HashSet<string>();
            var shorts = new HashSet<string>();
            foreach (var item in ItemDatabase.AllItems)
            {
                string name = ItemDatabase.DisplayName(item);
                Assert.IsTrue(names.Add(name), $"{item} 의 이름 \"{name}\" 이 다른 아이템과 겹친다");
                string shortName = ItemDatabase.ShortName(item);
                Assert.IsNotEmpty(shortName, $"{item} 의 약자가 비었다");
                Assert.IsTrue(shorts.Add(shortName), $"{item} 의 약자 \"{shortName}\" 이 다른 아이템과 겹친다");
            }
        }

        // ── 설치물 카탈로그 ──────────────────────────────────────────────

        [Test]
        public void Placeable_키와_이름은_변종마다_다르고_카탈로그에_한_번씩만_든다()
        {
            var atv = new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.Atv);
            var small = new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.SmallTruck);
            var large = new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.LargeTruck);
            Assert.AreEqual("Vehicle_Atv", atv.Id);
            Assert.AreEqual("Vehicle_SmallTruck", small.Id);
            Assert.AreEqual("Vehicle_LargeTruck", large.Id);
            Assert.AreNotEqual(atv.Id, small.Id, "같은 Kind 에 변종이 여럿이면 Id 가 충돌한다 (사전 키)");
            Assert.AreNotEqual(small.Id, large.Id);
            Assert.AreEqual("ATV", atv.DisplayName);
            Assert.AreEqual("소형 트럭", small.DisplayName);
            Assert.AreEqual("대형 트럭", large.DisplayName);
            Assert.AreEqual("차량", atv.KindName);
            Assert.AreEqual("차량", small.KindName);
            Assert.AreEqual("차량", large.KindName);

            var ids = new HashSet<string>();
            int vehicles = 0;
            foreach (var p in PlaceableCatalog.All)
            {
                Assert.IsTrue(ids.Add(p.Id), $"설치물 키 {p.Id} 가 겹친다");
                if (p.Kind == PlaceableKind.Vehicle) vehicles++;
            }
            Assert.AreEqual(VehicleSpec.KindCount, vehicles, "차량 세 종류가 한 줄씩 등록돼야 한다");
            Assert.AreEqual(VehicleSpec.KindCount, PlaceableCatalog.CountOf(PlaceableKind.Vehicle));
            Assert.IsTrue(atv.Same(PlaceableCatalog.First(PlaceableKind.Vehicle)), "차량 묶음의 첫 변종은 ATV 다");
            Assert.IsTrue(PlaceableCatalog.Contains(small));
            Assert.IsTrue(PlaceableCatalog.Contains(large));

            // R 순환 순서 = VehicleKind 순서.
            int expectedKind = 0;
            foreach (var p in PlaceableCatalog.Of(PlaceableKind.Vehicle))
                Assert.AreEqual(expectedKind++, p.Variant, "차량 설치물의 카탈로그 순서가 VehicleKind 순서와 다르다");
        }

        // ── 상점 카탈로그 ────────────────────────────────────────────────

        [TestCase(VehicleKind.Atv, "Vehicle_Atv", "ATV", 2500, 1750)]
        [TestCase(VehicleKind.SmallTruck, "Vehicle_SmallTruck", "소형 트럭", 6000, 4200)]
        [TestCase(VehicleKind.LargeTruck, "Vehicle_LargeTruck", "대형 트럭", 12000, 8400)]
        public void 상점_카탈로그의_차량_줄_가격은_단일_출처이고_비중첩_차량_구획이다(VehicleKind kind, string id, string name, int price, int resale)
        {
            ShopGood? found = null;
            int count = 0;
            var ids = new HashSet<string>();
            foreach (var g in ShopCatalog.All)
            {
                Assert.IsTrue(ids.Add(g.Id), $"상품 키 {g.Id} 가 겹친다 (ShopView 사전 키 — 조용히 덮어써서 행의 버튼이 사라진다)");
                if (g.Kind != ShopGoodKind.Vehicle) continue;
                count++;
                if (g.Variant == (int)kind) found = g;
            }
            Assert.AreEqual(VehicleSpec.KindCount, count, "차량 세 종류가 한 줄씩 팔려야 한다");
            Assert.IsTrue(found.HasValue, $"{kind} 줄이 카탈로그에 없다");
            var good = found.Value;

            Assert.AreEqual((int)kind, good.Variant);
            Assert.AreEqual(id, good.Id);
            Assert.AreEqual(name, good.DisplayName);
            Assert.AreEqual(price, good.Price, $"임시값 {name} {price:N0}");
            Assert.AreEqual(PriceTable.VehiclePrice(kind), good.Price);
            Assert.AreEqual(VehicleSpec.Price(kind), good.Price, "가격의 단일 출처는 PriceTable 하나");
            Assert.AreEqual(Mathf.FloorToInt(price * PriceTable.EquipmentResaleRate), good.Resale);
            Assert.AreEqual(resale, good.Resale, "재판매 70%");

            Assert.IsFalse(good.Stackable, "차량은 종류당 한 대 — 수레처럼 \"보유 중\" 이면 못 산다");
            Assert.IsFalse(good.BulkBuy);
            Assert.AreEqual("차량", good.SectionTitle);
            Assert.AreEqual(ItemDatabase.ItemOf(kind), Shop.ItemOf(good));
            Assert.AreNotEqual(ItemType.None, Shop.ItemOf(good));

            // 구획 목록에 대표 Kind 가 있고, 그 구획은 차량만 든다 (안 그러면 상품이 화면에서 사라진다).
            CollectionAssert.Contains(ShopCatalog.Sections, ShopGoodKind.Vehicle);
            int inSection = 0;
            foreach (var g in ShopCatalog.Of(ShopGoodKind.Vehicle))
            {
                inSection++;
                Assert.AreEqual(ShopGoodKind.Vehicle, g.Kind);
            }
            Assert.AreEqual(VehicleSpec.KindCount, inSection);
        }

        [Test]
        public void 가격은_칸_수가_늘수록_비싸고_입구_단계_가격과_PriceTable_상수가_같다()
        {
            Assert.AreEqual(PriceTable.AtvPrice, ShopPrice(VehicleKind.Atv));
            Assert.AreEqual(PriceTable.SmallTruckPrice, ShopPrice(VehicleKind.SmallTruck));
            Assert.AreEqual(PriceTable.LargeTruckPrice, ShopPrice(VehicleKind.LargeTruck));
            Assert.Less(ShopPrice(VehicleKind.Atv), ShopPrice(VehicleKind.SmallTruck));
            Assert.Less(ShopPrice(VehicleKind.SmallTruck), ShopPrice(VehicleKind.LargeTruck));
            // 입구 3단계(트럭 크기, 5,000)가 소형 트럭(6,000)보다 싸다 — 입구를 넓힌 뒤 트럭을 사는 순서로 읽힌다 (PriceTable 주석).
            Assert.Less(PriceTable.EntranceStage3Price, PriceTable.SmallTruckPrice);
        }

        static int ShopPrice(VehicleKind kind) => new ShopGood(ShopGoodKind.Vehicle, (int)kind).Price;

        // ── Shop 순수 규칙 (콜백 · 보유 중 · 재판매) ──────────────────────

        static ShopGood Atv => new ShopGood(ShopGoodKind.Vehicle, (int)VehicleKind.Atv);

        [Test]
        public void 콜백_없는_Shop_은_차량_보유를_인벤만_세고_null_에_안전하다()
        {
            var inventory = new Inventory();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());

            Assert.IsNull(shop.VehiclePlaced);
            Assert.AreEqual(0, shop.OwnedCount(Atv));
            Assert.IsFalse(shop.CanSell(Atv));
            Assert.IsFalse(shop.CanBuy(Atv), "돈이 없다");

            finances.Earn(10000);
            Assert.IsTrue(shop.CanBuy(Atv));
            Assert.AreEqual(1, shop.Buy(Atv, 5), "비중첩이라 몇 개를 요청해도 한 대만 산다");
            Assert.AreEqual(10000 - 2500, finances.Money);
            Assert.AreEqual(1, inventory.TotalCount(ItemType.Atv));
            Assert.AreEqual(1, inventory.UsedSlots(), "인벤 한 칸");
            Assert.AreEqual(1, shop.OwnedCount(Atv));
            Assert.AreEqual("보유 중", shop.BuyBlockReason(Atv));
            Assert.IsFalse(shop.CanBuy(Atv));
            Assert.AreEqual(0, shop.Buy(Atv, 1), "두 대째는 못 산다");
            Assert.AreEqual(10000 - 2500, finances.Money, "돈이 두 번 빠지면 안 된다");

            Assert.IsTrue(shop.CanSell(Atv));
            Assert.AreEqual(1750, shop.Sell(Atv), "70% 재판매");
            Assert.AreEqual(10000 - 2500 + 1750, finances.Money);
            Assert.AreEqual(0, inventory.TotalCount(ItemType.Atv));
            Assert.AreEqual(0, shop.Sell(Atv), "팔 게 없으면 0원");
        }

        [Test]
        public void 땅에_설치된_ATV_도_보유_중이라_못_사고_인벤에_없으니_못_판다()
        {
            var inventory = new Inventory();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());
            bool placed = true;
            shop.VehiclePlaced = kind => kind == VehicleKind.Atv && placed;
            finances.Earn(10000);

            Assert.AreEqual(1, shop.OwnedCount(Atv), "설치돼 있으면 보유 1");
            Assert.AreEqual("보유 중", shop.BuyBlockReason(Atv));
            Assert.IsFalse(shop.CanBuy(Atv));
            Assert.AreEqual(0, shop.Buy(Atv, 1));
            Assert.AreEqual(10000, finances.Money, "거부된 구매는 돈이 안 빠진다");
            Assert.AreEqual(0, inventory.TotalCount(ItemType.Atv));

            // 설치된 차는 소리 없이 사라지면 안 된다 — 철거(X)로 인벤에 돌려놓은 뒤에 판다.
            Assert.IsFalse(shop.CanSell(Atv), "설치된 차량은 못 판다");
            Assert.AreEqual(0, shop.Sell(Atv));
            Assert.AreEqual(10000, finances.Money);

            // 철거해서 인벤으로 돌아왔다: 인벤 1 + 설치 0 = 보유 1 → 여전히 못 사고, 이제 팔 수 있다.
            placed = false;
            inventory.Add(ItemType.Atv, 1);
            Assert.AreEqual(1, shop.OwnedCount(Atv));
            Assert.IsFalse(shop.CanBuy(Atv));
            Assert.IsTrue(shop.CanSell(Atv));

            // 인벤에도 있고 설치도 돼 있는 (비정상) 상태는 2로 센다 — 어쨌든 못 산다.
            placed = true;
            Assert.AreEqual(2, shop.OwnedCount(Atv));
            Assert.IsFalse(shop.CanBuy(Atv));
        }

        [Test]
        public void 아이템이_없는_범위_밖_종류는_상점이_사지도_팔지도_못한다_돈은_안_빠진다()
        {
            // 4단계 전에는 소형 트럭을 이 자리의 예로 썼다. 이제 세 종류 모두 아이템이 있으니 "아이템이 없는 종류" 는 범위 밖 값(깨진 세이브 등)뿐이다.
            var inventory = new Inventory();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());
            finances.Earn(100000);
            var ghost = new ShopGood(ShopGoodKind.Vehicle, 9);

            Assert.AreEqual(ItemType.None, Shop.ItemOf(ghost));
            Assert.AreEqual(0, shop.OwnedCount(ghost));
            Assert.IsFalse(shop.CanSell(ghost), "아이템이 없는 종류는 팔 게 없다");
            Assert.AreEqual(0, shop.Buy(ghost, 1), "아이템이 없으면 인벤에 못 넣는다 — 환불하고 0");
            Assert.AreEqual(100000, finances.Money, "넣지 못한 구매는 돈을 되돌린다");
            Assert.AreEqual(0, inventory.UsedSlots());
        }

        static ShopGood Good(VehicleKind kind) => new ShopGood(ShopGoodKind.Vehicle, (int)kind);

        [Test]
        public void 세_종류를_모두_사고_70퍼센트로_파는_동안_서로의_보유_여부를_건드리지_않는다()
        {
            var inventory = Inventory.CreatePlayer();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());
            finances.Earn(100000);

            // 비싼 것부터 사도 되고, 한 종류를 샀다고 다른 종류가 막히지 않는다 (종류당 한 대).
            foreach (var kind in new[] { VehicleKind.LargeTruck, VehicleKind.SmallTruck, VehicleKind.Atv })
            {
                var good = Good(kind);
                Assert.IsTrue(shop.CanBuy(good), $"{kind}: 다른 종류를 가졌다고 못 사면 안 된다");
                Assert.AreEqual(1, shop.Buy(good, 3), $"{kind}: 비중첩이라 한 대만 산다");
                Assert.AreEqual("보유 중", shop.BuyBlockReason(good));
            }
            Assert.AreEqual(100000 - 2500 - 6000 - 12000, finances.Money, "세 대 값이 정확히 빠져야 한다");
            Assert.AreEqual(1, inventory.TotalCount(ItemType.Atv));
            Assert.AreEqual(1, inventory.TotalCount(ItemType.SmallTruck));
            Assert.AreEqual(1, inventory.TotalCount(ItemType.LargeTruck));
            Assert.AreEqual(3, inventory.UsedSlots(), "종류마다 인벤 한 칸");
            foreach (VehicleKind kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
                Assert.AreEqual(1, shop.OwnedCount(Good(kind)));

            // 소형 트럭만 판다: 6,000 의 70% = 4,200. 다른 둘은 그대로 보유.
            int before = finances.Money;
            Assert.AreEqual(4200, shop.Sell(Good(VehicleKind.SmallTruck)));
            Assert.AreEqual(before + 4200, finances.Money);
            Assert.AreEqual(0, shop.OwnedCount(Good(VehicleKind.SmallTruck)));
            Assert.AreEqual(1, shop.OwnedCount(Good(VehicleKind.Atv)));
            Assert.AreEqual(1, shop.OwnedCount(Good(VehicleKind.LargeTruck)));
            Assert.IsTrue(shop.CanBuy(Good(VehicleKind.SmallTruck)), "판 종류는 다시 살 수 있다");
            Assert.IsFalse(shop.CanBuy(Good(VehicleKind.Atv)));

            // 대형 트럭: 12,000 의 70% = 8,400.
            Assert.AreEqual(8400, shop.Sell(Good(VehicleKind.LargeTruck)));
            Assert.AreEqual(0, shop.Sell(Good(VehicleKind.LargeTruck)), "팔 게 없으면 0원");
            Assert.AreEqual(1750, shop.Sell(Good(VehicleKind.Atv)));
            Assert.AreEqual(0, inventory.UsedSlots());
        }

        [Test]
        public void 한_종류가_땅에_설치돼_있어도_다른_종류의_보유_판매_구매는_그대로다()
        {
            var inventory = Inventory.CreatePlayer();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());
            finances.Earn(100000);
            var placed = new HashSet<VehicleKind> { VehicleKind.SmallTruck };
            shop.VehiclePlaced = kind => placed.Contains(kind);

            Assert.AreEqual(1, shop.OwnedCount(Good(VehicleKind.SmallTruck)), "설치된 소형 트럭은 보유 1");
            Assert.AreEqual(0, shop.OwnedCount(Good(VehicleKind.LargeTruck)), "소형 트럭이 설치됐다고 대형 트럭이 보유로 세어지면 안 된다");
            Assert.AreEqual(0, shop.OwnedCount(Good(VehicleKind.Atv)));
            Assert.IsFalse(shop.CanBuy(Good(VehicleKind.SmallTruck)));
            Assert.IsTrue(shop.CanBuy(Good(VehicleKind.LargeTruck)));
            Assert.IsTrue(shop.CanBuy(Good(VehicleKind.Atv)));
            Assert.AreEqual("보유 중", shop.BuyBlockReason(Good(VehicleKind.SmallTruck)));
            Assert.IsNull(shop.BuyBlockReason(Good(VehicleKind.LargeTruck)));

            // 설치된 소형 트럭은 못 팔고, 인벤에 든 대형 트럭은 판다.
            Assert.AreEqual(1, shop.Buy(Good(VehicleKind.LargeTruck), 1));
            Assert.IsFalse(shop.CanSell(Good(VehicleKind.SmallTruck)));
            Assert.AreEqual(0, shop.Sell(Good(VehicleKind.SmallTruck)));
            Assert.AreEqual(8400, shop.Sell(Good(VehicleKind.LargeTruck)));
            Assert.AreEqual(100000 - 12000 + 8400, finances.Money);

            // 설치된 소형 트럭을 걷어(인벤으로) 팔면 4,200.
            placed.Clear();
            inventory.Add(ItemType.SmallTruck, 1);
            Assert.AreEqual(4200, shop.Sell(Good(VehicleKind.SmallTruck)));
        }

        [Test]
        public void 인벤이_가득_차면_차량을_못_사고_돈은_그대로다()
        {
            var inventory = Inventory.CreatePlayer();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());
            finances.Earn(100000);
            inventory.Add(ItemType.CopperOre, inventory.SlotCount * Inventory.StackSize);
            Assert.AreEqual(0, inventory.RoomFor(ItemType.LargeTruck), "무대: 인벤이 꽉 차야 한다");

            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck })
            {
                Assert.IsFalse(shop.CanBuy(Good(kind)), $"{kind}: 인벤이 가득이면 못 산다");
                Assert.AreEqual("인벤 가득", shop.BuyBlockReason(Good(kind)));
                Assert.AreEqual(0, shop.Buy(Good(kind), 1));
            }
            Assert.AreEqual(100000, finances.Money, "거부된 구매는 돈이 안 빠진다");
        }

        // ── 세이브 형식 ──────────────────────────────────────────────────

        [Test]
        public void VehicleSave_는_JSON_왕복으로_그대로_남고_금지된_필드_이름을_쓰지_않는다()
        {
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.Vehicles);

            var file = new SaveFile { version = SaveFormat.CurrentVersion };
            Assert.IsNotNull(file.vehicles, "기본값은 빈 배열이어야 한다 (null 이면 구 코드가 NRE)");
            Assert.AreEqual(0, file.vehicles.Length);

            file.vehicles = new[]
            {
                new VehicleSave
                {
                    kind = (int)VehicleKind.Atv, posX = 12.5f, posY = -5.04f, posZ = 31.25f, yaw = 271.5f,
                    slotTypes = new[] { (int)ItemType.CopperOre, 0, (int)ItemType.GoldOre },
                    slotCounts = new[] { 100, 0, 7 },
                },
            };

            string json = JsonUtility.ToJson(file, true);
            StringAssert.Contains("\"vehicles\"", json);
            // 저장고·언로더 세이브 테스트가 JSON 전체를 문자열 치환해 이 이름을 찾는다 — 차량 필드가 가로채면 안 된다.
            var vehicleJson = JsonUtility.ToJson(file.vehicles[0], true);
            StringAssert.DoesNotContain("\"tier\"", vehicleJson);
            StringAssert.DoesNotContain("\"facing\"", vehicleJson);
            StringAssert.DoesNotContain("\"filterItem\"", vehicleJson);

            var back = JsonUtility.FromJson<SaveFile>(json);
            Assert.AreEqual(SaveVersion.Expected, back.version);
            Assert.AreEqual(1, back.vehicles.Length);
            var v = back.vehicles[0];
            Assert.AreEqual((int)VehicleKind.Atv, v.kind);
            Assert.AreEqual(12.5f, v.posX, 1e-6f);
            Assert.AreEqual(-5.04f, v.posY, 1e-6f);
            Assert.AreEqual(31.25f, v.posZ, 1e-6f);
            Assert.AreEqual(271.5f, v.yaw, 1e-6f);
            CollectionAssert.AreEqual(new[] { (int)ItemType.CopperOre, 0, (int)ItemType.GoldOre }, v.slotTypes);
            CollectionAssert.AreEqual(new[] { 100, 0, 7 }, v.slotCounts);

            // vehicles 필드가 없는 JSON(구버전은 어차피 버전 검사에서 거부된다)도 빈 배열로 읽힌다.
            var legacy = JsonUtility.FromJson<SaveFile>("{\"version\": 16}");
            Assert.IsNotNull(legacy.vehicles);
            Assert.AreEqual(0, legacy.vehicles.Length);
        }

        [Test]
        public void 세_대의_VehicleSave_는_칸_수가_15_50_100으로_달라도_JSON_왕복으로_칸_단위까지_그대로_남는다()
        {
            // 종류마다 인벤 칸 수가 다르다 (15 / 50 / 100) — 평행 배열 길이가 종류의 칸 수와 같아야 하고, 왕복해도 길이·순서가 안 변한다.
            var list = new List<VehicleSave>();
            foreach (var (kind, _, _) in Vehicles)
            {
                int slots = VehicleSpec.SlotCount(kind);
                var types = new int[slots];
                var counts = new int[slots];
                types[0] = (int)ItemType.CopperOre; counts[0] = 100;
                types[slots - 1] = (int)ItemType.GoldOre; counts[slots - 1] = 7 + (int)kind;   // 마지막 칸 — 칸 수가 잘리면 여기서 드러난다
                list.Add(new VehicleSave
                {
                    kind = (int)kind, posX = 10f + (int)kind, posY = 0.04f, posZ = 40f + 4f * (int)kind, yaw = 90f * (int)kind,
                    slotTypes = types, slotCounts = counts,
                });
            }
            Assert.AreEqual(15, list[0].slotTypes.Length);
            Assert.AreEqual(50, list[1].slotTypes.Length);
            Assert.AreEqual(100, list[2].slotTypes.Length);

            var file = new SaveFile { version = SaveFormat.CurrentVersion, vehicles = list.ToArray() };
            var back = JsonUtility.FromJson<SaveFile>(JsonUtility.ToJson(file));
            Assert.AreEqual(3, back.vehicles.Length);
            for (int i = 0; i < 3; i++)
            {
                var kind = (VehicleKind)i;
                var s = back.vehicles[i];
                Assert.AreEqual(i, s.kind);
                Assert.AreEqual(VehicleSpec.SlotCount(kind), s.slotTypes.Length, $"{kind}: 칸 수(종류 표)와 저장된 배열 길이가 다르다");
                Assert.AreEqual(VehicleSpec.SlotCount(kind), s.slotCounts.Length);
                CollectionAssert.AreEqual(list[i].slotTypes, s.slotTypes, $"{kind}: 칸 종류가 왕복에서 달라졌다");
                CollectionAssert.AreEqual(list[i].slotCounts, s.slotCounts, $"{kind}: 칸 개수가 왕복에서 달라졌다");
                Assert.AreEqual(list[i].posX, s.posX, 1e-6f);
                Assert.AreEqual(list[i].posZ, s.posZ, 1e-6f);
                Assert.AreEqual(list[i].yaw, s.yaw, 1e-6f);
            }
        }

        [Test]
        public void 세이브에_들어갈_종류_값은_VehicleSpec_범위_검사와_같다()
        {
            Assert.IsTrue(VehicleSpec.IsValid((int)VehicleKind.Atv));
            Assert.IsTrue(VehicleSpec.IsValid((int)VehicleKind.LargeTruck));
            Assert.IsFalse(VehicleSpec.IsValid(-1));
            Assert.IsFalse(VehicleSpec.IsValid(VehicleSpec.KindCount));
        }
    }
}
