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
    /// 3단계(차량) 아이템·상점 카탈로그·세이브 형식의 **순수 규칙** — 씬 없이 확인할 수 있는 것만. 3b 의 스코프는 ATV 만 등록하는 것이다
    /// (소형·대형 트럭의 아이템 62·63·상점 행은 4단계가 채우므로 여기서 "아직 비어 있음" 도 못 박는다).
    ///  - 아이템: 값 61 은 세이브 값이라 고정, 다른 아이템과 안 겹침, ItemOf(Placeable)/TryGetPlaceable 왕복, 이름·약자 충돌 없음
    ///  - 설치물 카탈로그: Placeable.Id 가 변종마다 다르다(키 충돌 방지), 종류가 default(상자)로 새지 않는다
    ///  - 상점 카탈로그: ShopGood.Id 충돌 없음, 가격은 VehicleSpec/PriceTable 단일 출처, "보유 중"(비중첩), 구획 "차량"
    ///  - Shop 순수 규칙: 콜백 없이도 null 에 안전, 설치된 차량이 "보유 중" 에 든다, 판매는 인벤에 든 것만
    ///  - 세이브 형식: VehicleSave 가 JSON 왕복으로 그대로 남는다 (필드 이름 tier/facing/filterItem 을 안 쓴다)
    /// 실제 상점 UI·판매 합산·세이브 왕복은 PlayMode 의 VehicleShopTests / VehicleSaveTests.
    /// </summary>
    public class VehicleItemTests
    {
        // ── 아이템 ──────────────────────────────────────────────────────

        [Test]
        public void ATV_아이템_값은_세이브_값이라_61로_고정이고_다른_아이템과_겹치지_않는다()
        {
            Assert.AreEqual(61, (int)ItemType.Atv, "ATV 아이템 값이 바뀌었다 — 세이브가 (int) 로 그대로 쓴다");
            Assert.AreEqual(60, (int)ItemType.Minecart, "기존 값이 바뀌었다 — 수레 60");

            var seen = new HashSet<int>();
            foreach (var item in ItemDatabase.AllItems)
                Assert.IsTrue(seen.Add((int)item), $"{item} 의 값 {(int)item} 이 다른 아이템과 겹친다");
            Assert.IsTrue(seen.Contains((int)ItemType.Atv), "ATV 가 AllItems 에 없다");

            // 62·63 은 4단계(소형·대형 트럭)가 채운다 — 3단계에서는 값만 비어 있다 (다른 아이템이 가로채지 않았다).
            Assert.IsFalse(seen.Contains(62), "62 는 소형 트럭 자리다 (4단계) — 다른 아이템이 차지했다");
            Assert.IsFalse(seen.Contains(63), "63 은 대형 트럭 자리다 (4단계) — 다른 아이템이 차지했다");

            Assert.IsTrue(ItemDatabase.IsVehicle(ItemType.Atv));
            Assert.IsFalse(ItemDatabase.IsVehicle(ItemType.Minecart));
            Assert.IsFalse(ItemDatabase.IsOre(ItemType.Atv), "차량은 광석이 아니다 — 상점 일괄 판매에 끼면 장비가 0원에 사라진다");
            CollectionAssert.DoesNotContain(ItemDatabase.Ores, ItemType.Atv);
            Assert.AreEqual(0, ProjectMine.Economy.PriceTable.SellPrice(ItemType.Atv), "차량은 광석 판매가가 없다 (70% 재판매는 장비 경로)");
        }

        [Test]
        public void 아이템과_설치물이_서로_정확히_대응한다_ATV()
        {
            ItemType item = ItemDatabase.ItemOf(VehicleKind.Atv);
            Assert.AreEqual(ItemType.Atv, item);
            Assert.IsTrue(ItemDatabase.IsPlaceable(item), "ATV 가 설치물 아이템으로 안 잡힌다");

            Assert.IsTrue(ItemDatabase.TryGetPlaceable(item, out var placeable));
            Assert.AreEqual(PlaceableKind.Vehicle, placeable.Kind, "차량이 default(상자)로 샜다 — 핫바에서 Q 가 상자를 놓게 된다");
            Assert.AreEqual((int)VehicleKind.Atv, placeable.Variant);
            Assert.AreEqual(item, ItemDatabase.ItemOf(placeable), "왕복 변환이 어긋난다");
            Assert.IsTrue(PlaceableCatalog.Contains(placeable), "PlaceableCatalog 에 ATV 가 없다");

            Assert.IsTrue(ItemDatabase.TryGetVehicle(item, out var kind));
            Assert.AreEqual(VehicleKind.Atv, kind);
            Assert.AreEqual(item, ItemDatabase.ItemOf(kind));

            // 차량이 아닌 아이템은 차량으로 안 읽힌다.
            foreach (var other in ItemDatabase.AllItems)
            {
                if (other == ItemType.Atv) continue;
                Assert.IsFalse(ItemDatabase.TryGetVehicle(other, out _), $"{other} 가 차량으로 읽힌다");
                if (ItemDatabase.TryGetPlaceable(other, out var p))
                    Assert.AreNotEqual(PlaceableKind.Vehicle, p.Kind, $"{other} 가 차량 설치물로 읽힌다");
            }
        }

        [Test]
        public void 아직_아이템이_없는_트럭과_범위_밖_종류는_None_이고_상자로_뭉개지지_않는다()
        {
            // 4단계가 62·63 을 채우면 이 단언을 고친다. 그때까지는 "아이템이 없다" 가 정상이다.
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf(VehicleKind.SmallTruck));
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf(VehicleKind.LargeTruck));
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf((VehicleKind)9), "범위 밖 종류는 아무것도 아님으로 돌려 호출부가 거부하게 한다");
            Assert.AreEqual(ItemType.None, ItemDatabase.ItemOf(new Placeable(PlaceableKind.Vehicle, 9)));

            Assert.IsFalse(ItemDatabase.TryGetPlaceable((ItemType)62, out _));
            Assert.IsFalse(ItemDatabase.TryGetPlaceable((ItemType)63, out _));
            Assert.IsFalse(ItemDatabase.IsPlaceable((ItemType)62));
        }

        [Test]
        public void 이름과_약자가_다른_아이템과_겹치지_않고_명세와_같다()
        {
            Assert.AreEqual("ATV", ItemDatabase.DisplayName(ItemType.Atv));
            Assert.AreEqual(VehicleSpec.DisplayName(VehicleKind.Atv), ItemDatabase.DisplayName(ItemType.Atv));
            Assert.AreEqual(VehicleSpec.ShortName(VehicleKind.Atv), ItemDatabase.ShortName(ItemType.Atv));
            Assert.IsNotEmpty(ItemDatabase.ShortName(ItemType.Atv), "핫바 칸 글자(아이콘 대용)가 비었다");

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
        public void Placeable_키와_이름은_변종마다_다르고_카탈로그에_한_번만_든다()
        {
            var atv = new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.Atv);
            var small = new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.SmallTruck);
            Assert.AreEqual("Vehicle_Atv", atv.Id);
            Assert.AreNotEqual(atv.Id, small.Id, "같은 Kind 에 변종이 여럿이면 Id 가 충돌한다 (사전 키)");
            Assert.AreEqual("ATV", atv.DisplayName);
            Assert.AreEqual("소형 트럭", small.DisplayName);
            Assert.AreEqual("차량", atv.KindName);

            var ids = new HashSet<string>();
            int vehicles = 0;
            foreach (var p in PlaceableCatalog.All)
            {
                Assert.IsTrue(ids.Add(p.Id), $"설치물 키 {p.Id} 가 겹친다");
                if (p.Kind == PlaceableKind.Vehicle) vehicles++;
            }
            Assert.AreEqual(1, vehicles, "3단계는 ATV 한 줄만 등록한다 (트럭은 4단계)");
            Assert.AreEqual(1, PlaceableCatalog.CountOf(PlaceableKind.Vehicle));
            Assert.IsTrue(atv.Same(PlaceableCatalog.First(PlaceableKind.Vehicle)));
        }

        // ── 상점 카탈로그 ────────────────────────────────────────────────

        [Test]
        public void 상점_카탈로그의_ATV_한_줄_가격은_단일_출처이고_비중첩_차량_구획이다()
        {
            ShopGood? found = null;
            int count = 0;
            var ids = new HashSet<string>();
            foreach (var g in ShopCatalog.All)
            {
                Assert.IsTrue(ids.Add(g.Id), $"상품 키 {g.Id} 가 겹친다 (ShopView 사전 키 — 조용히 덮어써서 행의 버튼이 사라진다)");
                if (g.Kind != ShopGoodKind.Vehicle) continue;
                count++;
                found = g;
            }
            Assert.AreEqual(1, count, "3단계는 ATV 한 줄만 판다 (트럭은 4단계)");
            var good = found.Value;

            Assert.AreEqual((int)VehicleKind.Atv, good.Variant);
            Assert.AreEqual("Vehicle_Atv", good.Id);
            Assert.AreEqual("ATV", good.DisplayName);
            Assert.AreEqual(2500, good.Price, "임시값 ATV 2,500");
            Assert.AreEqual(PriceTable.AtvPrice, good.Price);
            Assert.AreEqual(PriceTable.VehiclePrice(VehicleKind.Atv), good.Price);
            Assert.AreEqual(VehicleSpec.Price(VehicleKind.Atv), good.Price, "가격의 단일 출처는 PriceTable 하나");
            Assert.AreEqual(Mathf.FloorToInt(2500 * PriceTable.EquipmentResaleRate), good.Resale);
            Assert.AreEqual(1750, good.Resale, "재판매 70%");

            Assert.IsFalse(good.Stackable, "차량은 종류당 한 대 — 수레처럼 \"보유 중\" 이면 못 산다");
            Assert.IsFalse(good.BulkBuy);
            Assert.AreEqual("차량", good.SectionTitle);
            Assert.AreEqual(ItemType.Atv, Shop.ItemOf(good));

            // 구획 목록에 대표 Kind 가 있고, 그 구획은 차량만 든다 (안 그러면 상품이 화면에서 사라진다).
            CollectionAssert.Contains(ShopCatalog.Sections, ShopGoodKind.Vehicle);
            int inSection = 0;
            foreach (var g in ShopCatalog.Of(ShopGoodKind.Vehicle))
            {
                inSection++;
                Assert.AreEqual(ShopGoodKind.Vehicle, g.Kind);
            }
            Assert.AreEqual(1, inSection);
        }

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
        public void 아이템이_없는_종류는_상점이_사지도_팔지도_못한다_돈은_안_빠진다()
        {
            var inventory = new Inventory();
            var finances = new Finances();
            var shop = new Shop(inventory, finances, new PickaxeRack());
            finances.Earn(100000);
            var small = new ShopGood(ShopGoodKind.Vehicle, (int)VehicleKind.SmallTruck);   // 4단계 상품 — 3단계 카탈로그엔 없다

            Assert.AreEqual(0, shop.OwnedCount(small));
            Assert.IsFalse(shop.CanSell(small), "아이템이 없는 종류는 팔 게 없다");
            Assert.AreEqual(0, shop.Buy(small, 1), "아이템이 없으면 인벤에 못 넣는다 — 환불하고 0");
            Assert.AreEqual(100000, finances.Money, "넣지 못한 구매는 돈을 되돌린다");
            Assert.AreEqual(0, inventory.UsedSlots());
        }

        // ── 세이브 형식 ──────────────────────────────────────────────────

        [Test]
        public void VehicleSave_는_JSON_왕복으로_그대로_남고_금지된_필드_이름을_쓰지_않는다()
        {
            Assert.GreaterOrEqual(SaveVersion.Expected, SaveVersion.Vehicles);

            var file = new SaveFile();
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
        public void 세이브에_들어갈_종류_값은_VehicleSpec_범위_검사와_같다()
        {
            Assert.IsTrue(VehicleSpec.IsValid((int)VehicleKind.Atv));
            Assert.IsTrue(VehicleSpec.IsValid((int)VehicleKind.LargeTruck));
            Assert.IsFalse(VehicleSpec.IsValid(-1));
            Assert.IsFalse(VehicleSpec.IsValid(VehicleSpec.KindCount));
        }
    }
}
