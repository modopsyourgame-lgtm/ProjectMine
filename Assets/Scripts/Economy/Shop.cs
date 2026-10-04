using System;
using System.Collections.Generic;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;

namespace ProjectMine.Economy
{
    /// <summary>
    /// 상점/은행 거래 로직. UI 와 분리해 뒀기 때문에 씬 없이 테스트할 수 있다.
    ///
    /// SPEC 7장: 이자 없음, 장비 판매가 = 구매가의 70%.
    /// SPEC 4장: 곡괭이 3티어만 판다. 광산 입구 확장은 1단계 범위 밖이다.
    /// </summary>
    public class Shop
    {
        readonly Inventory inventory;
        readonly Finances finances;
        readonly PickaxeRack rack;

        public Shop(Inventory inventory, Finances finances, PickaxeRack rack)
        {
            this.inventory = inventory;
            this.finances = finances;
            this.rack = rack;

            // 곡괭이 보유는 인벤에서 파생한다. 안 물린 랙(순수 클래스 테스트)은 여기서 물려 준다.
            if (rack != null && !rack.IsBound) rack.Bind(inventory);
        }

        /// <summary>
        /// 상점 앞에 세워 둔 광산수레의 인벤을 돌려주는 함수. 수레가 멀면 null 을 돌려주면 된다.
        ///
        /// Shop 이 Minecart 를 직접 참조하지 않는 이유는 계층 때문이다.
        /// Minecart 는 World 에 있고 Shop 은 Economy 에 있다. 거리 판정은 부르는 쪽이 한다.
        /// </summary>
        public Func<Inventory> NearbyStorage { get; set; }

        /// <summary>
        /// 2c: 상점 앞 저장소 **전부**(수레 + 상자들). 하역장이 상점 앞 상자에 부어 놓은 광석은 수레가 옆에 서 있어도
        /// 팔려야 한다 — 하나만 돌려주던 NearbyStorage 는 수레가 상자를 가렸다. 이게 있으면 NearbyStorage 는 안 본다.
        /// </summary>
        public Func<IReadOnlyList<Inventory>> NearbyStorages { get; set; }

        readonly List<Inventory> single = new List<Inventory>(1);

        IReadOnlyList<Inventory> Storages
        {
            get
            {
                if (NearbyStorages != null) return NearbyStorages() ?? System.Array.Empty<Inventory>();
                single.Clear();
                var one = NearbyStorage?.Invoke();
                if (one != null) single.Add(one);
                return single;
            }
        }

        /// <summary>플레이어 인벤 + (있으면) 상점 앞 수레·상자의 개수를 합쳐 센다.</summary>
        public int CountAvailable(ItemType type)
        {
            int n = inventory.TotalCount(type);
            foreach (var storage in Storages)
                if (storage != null) n += storage.TotalCount(type);
            return n;
        }

        // --- 판매 ---

        /// <summary>이 종류를 전부 팔면 받을 금액. 상점 앞 수레의 것도 포함한다.</summary>
        public int SellValue(ItemType type) => CountAvailable(type) * PriceTable.SellPrice(type);

        /// <summary>
        /// 이 종류를 전부 판다. 받은 금액을 돌려준다.
        /// 플레이어 인벤을 먼저 비우고, 상점 앞에 수레가 있으면 그 안의 것까지 판다.
        /// </summary>
        public int SellAll(ItemType type)
        {
            int count = CountAvailable(type);
            if (count <= 0) return 0;

            int payout = count * PriceTable.SellPrice(type);
            int fromPlayer = inventory.Remove(type, count);
            int remaining = count - fromPlayer;
            foreach (var storage in Storages)
            {
                if (remaining <= 0) break;
                if (storage != null) remaining -= storage.Remove(type, remaining);
            }

            finances.Earn(payout);
            return payout;
        }

        /// <summary>
        /// 이 종류를 한 개만 판다. 받은 금액을 돌려준다 (없으면 0).
        /// 플레이어 인벤에 있으면 그쪽에서, 없으면 상점 앞 수레에서 뺀다.
        /// </summary>
        public int SellOne(ItemType type)
        {
            if (CountAvailable(type) <= 0) return 0;

            int removed = inventory.Remove(type, 1);
            if (removed <= 0)
            {
                foreach (var storage in Storages)
                {
                    if (storage != null && storage.Remove(type, 1) > 0) { removed = 1; break; }
                }
                if (removed <= 0) return 0;
            }

            int payout = PriceTable.SellPrice(type);
            finances.Earn(payout);
            return payout;
        }

        /// <summary>
        /// 인벤(그리고 상점 앞 수레)의 모든 광석·사금을 판다.
        /// **광석만이다.** 인벤에 곡괭이·설치물이 같이 들어 있으므로 전 종류를 돌면 장비가 0원에 사라진다.
        /// </summary>
        public int SellEverything()
        {
            int total = 0;
            foreach (var type in ItemDatabase.Ores)
                total += SellAll(type);
            return total;
        }

        // --- 곡괭이 ---

        public bool CanBuy(PickaxeTier tier) =>
            !rack.Owns(tier)
            && finances.Money >= PriceTable.PickaxePrice(tier)
            && inventory.RoomFor(ItemDatabase.ItemOf(tier)) >= 1;

        /// <summary>산 곡괭이는 인벤에 들어가고 즉시 장착된다. 자리가 없으면 안 산다.</summary>
        public bool BuyPickaxe(PickaxeTier tier)
        {
            if (!CanBuy(tier)) return false;
            if (!finances.TrySpend(PriceTable.PickaxePrice(tier))) return false;
            if (!rack.Add(tier))
            {
                finances.Earn(PriceTable.PickaxePrice(tier));   // 인벤에 못 넣었다 — 돈만 사라지면 안 된다
                return false;
            }
            return true;
        }

        public bool CanSell(PickaxeTier tier) => rack.Owns(tier);

        // --- 카탈로그 기반 구매/판매 ---
        //
        // 곡괭이·수레·추출기·상자를 한 경로로 다룬다. UI 가 ShopCatalog.All 을 돌며
        // 이 메서드들만 부르므로, 카탈로그에 한 줄 추가하면 구매·판매·표시가 함께 따라온다.

        /// <summary>
        /// 수레가 레일 위에 설치돼 있는가. 수레 실체는 MachineYard 가 쥐고 있고 Economy 는 World 를 모르므로 콜백으로 받는다.
        /// "한 대" 규칙의 반쪽 — 인벤에 있든 설치돼 있든 더 못 산다 (SPEC 4-1).
        /// </summary>
        public Func<bool> CartPlaced { get; set; }

        /// <summary>
        /// 이 상품에 대응하는 인벤 아이템. 수레도 아이템이다(레일 칸에 설치하는 설치물).
        /// 산 것은 인벤에 들어가고(핫바에 같은 종류가 있으면 그 칸으로), 되파는 것은 인벤에서 빠진다.
        /// </summary>
        public static ItemType ItemOf(in ShopGood good)
        {
            switch (good.Kind)
            {
                case ShopGoodKind.Pickaxe: return ItemDatabase.ItemOf((PickaxeTier)good.Variant);
                case ShopGoodKind.Extractor: return ItemDatabase.ItemOf((ExtractorTier)good.Variant);
                case ShopGoodKind.StorageBox: return ItemDatabase.ItemOf((StorageTier)good.Variant);
                case ShopGoodKind.Conveyor: return ItemDatabase.ItemOf((ConveyorKind)good.Variant);
                case ShopGoodKind.Rail: return ItemDatabase.ItemOf((RailKind)good.Variant);
                case ShopGoodKind.Lever: return ItemType.Lever;
                case ShopGoodKind.Dock: return ItemDatabase.ItemOf((DockMode)good.Variant);
                case ShopGoodKind.Vendor: return ItemType.Vendor;
                case ShopGoodKind.Unloader: return ItemType.Unloader;
                case ShopGoodKind.Furnace: return ItemType.Furnace;
                case ShopGoodKind.Caster: return ItemType.Caster;
                case ShopGoodKind.Combiner: return ItemType.Combiner;
                case ShopGoodKind.Minecart: return ItemType.Minecart;
                case ShopGoodKind.Flattener: return ItemType.Flattener;
                default: return ItemType.None;
            }
        }

        /// <summary>지금 몇 개 갖고 있는가 (인벤 기준). 곡괭이는 0 또는 1, 수레는 인벤 + 설치된 것 (0 또는 1).</summary>
        public int OwnedCount(in ShopGood good)
        {
            switch (good.Kind)
            {
                case ShopGoodKind.Pickaxe:
                    return rack.Owns((PickaxeTier)good.Variant) ? 1 : 0;
                case ShopGoodKind.Minecart:
                    return inventory.TotalCount(ItemType.Minecart) + (CartPlaced != null && CartPlaced() ? 1 : 0);
                case ShopGoodKind.Extractor:
                case ShopGoodKind.StorageBox:
                case ShopGoodKind.Conveyor:
                case ShopGoodKind.Rail:
                case ShopGoodKind.Lever:
                case ShopGoodKind.Dock:
                case ShopGoodKind.Vendor:
                case ShopGoodKind.Unloader:
                case ShopGoodKind.Furnace:
                case ShopGoodKind.Caster:
                case ShopGoodKind.Combiner:
                case ShopGoodKind.Flattener:
                    return inventory.TotalCount(ItemOf(good));
                default:
                    UnityEngine.Debug.LogError($"[상점] {good.Kind} 의 보유 수를 셀 줄 모른다 — OwnedCount 에 case 를 빠뜨렸다.");
                    return 0;
            }
        }

        /// <summary>인벤에 이 상품 한 개 들어갈 자리가 있는가 (곡괭이는 랙이 인벤을 쓴다).</summary>
        public bool HasRoomFor(in ShopGood good)
        {
            var item = ItemOf(good);
            return item == ItemType.None || inventory.RoomFor(item) >= 1;
        }

        public bool CanBuy(in ShopGood good)
        {
            if (finances.Money < good.Price) return false;
            if (!HasRoomFor(good)) return false;
            // 여러 개 살 수 있는 물건은 개수 제한이 없고, 나머지는 이미 있으면 못 산다.
            return good.Stackable || OwnedCount(good) == 0;
        }

        /// <summary>왜 못 사는가. 버튼 옆 안내용. 살 수 있으면 null.</summary>
        public string BuyBlockReason(in ShopGood good)
        {
            if (!good.Stackable && OwnedCount(good) > 0) return "보유 중";
            if (finances.Money < good.Price) return "돈 부족";
            if (!HasRoomFor(good)) return "인벤 가득";
            return null;
        }

        public bool Buy(in ShopGood good) => Buy(good, 1) > 0;

        /// <summary>
        /// 여러 개를 한 번에 산다. 실제로 산 개수를 돌려준다 — 돈이 모자라면 살 수 있는 만큼만 산다.
        ///
        /// 컨베이어는 라인 하나에 수십 개가 들어간다. 클릭당 1개면 상점에서 100번을 눌러야 한다.
        /// </summary>
        public int Buy(in ShopGood good, int amount)
        {
            if (amount <= 0) return 0;
            if (!good.Stackable) amount = 1;

            int bought = 0;
            for (int i = 0; i < amount; i++)
            {
                if (!CanBuy(good)) break;
                if (!finances.TrySpend(good.Price)) break;

                bool delivered;
                switch (good.Kind)
                {
                    case ShopGoodKind.Pickaxe:
                        delivered = rack.Add((PickaxeTier)good.Variant);
                        break;
                    case ShopGoodKind.Minecart:
                    case ShopGoodKind.Extractor:
                    case ShopGoodKind.StorageBox:
                    case ShopGoodKind.Conveyor:
                    case ShopGoodKind.Rail:
                    case ShopGoodKind.Lever:
                    case ShopGoodKind.Dock:
                    case ShopGoodKind.Vendor:
                    case ShopGoodKind.Unloader:
                    case ShopGoodKind.Furnace:
                    case ShopGoodKind.Caster:
                    case ShopGoodKind.Combiner:
                    case ShopGoodKind.Flattener:
                        delivered = inventory.Add(ItemOf(good), 1) == 1;
                        break;
                    default:
                        UnityEngine.Debug.LogError($"[상점] {good.Kind} 를 살 줄 모른다 — Buy 에 case 를 빠뜨렸다.");
                        delivered = false;
                        break;
                }

                if (!delivered)
                {
                    // 인벤에 못 넣었다(가득 참). 돈만 사라지면 안 되므로 되돌리고 멈춘다.
                    finances.Earn(good.Price);
                    return bought;
                }
                bought++;
            }
            return bought;
        }

        /// <summary>팔 수 있는가. 수레는 **인벤에 든 것만** — 설치된 수레는 철거 모드로 걷어 인벤으로 되돌린 뒤에 판다.</summary>
        public bool CanSell(in ShopGood good) =>
            good.Kind == ShopGoodKind.Minecart ? inventory.TotalCount(ItemType.Minecart) > 0 : OwnedCount(good) > 0;

        /// <summary>
        /// SPEC 7장 장비 판매가 = 구매가의 70%. 받은 금액을 돌려준다.
        ///
        /// 설치된 추출기·상자가 아니라 **인벤에 든 것**만 판다. 이미 놓아 둔 것은
        /// 철거 모드로 걷어 인벤으로 되돌린 뒤에 팔아야 한다 — 안 그러면 땅에 놓인 물건이
        /// 소리 없이 사라진다. 인벤에서 빼지 못하면 돈도 안 준다.
        /// </summary>
        public int Sell(in ShopGood good)
        {
            if (!CanSell(good)) return 0;

            switch (good.Kind)
            {
                case ShopGoodKind.Pickaxe:
                    if (!rack.Remove((PickaxeTier)good.Variant)) return 0;
                    break;
                case ShopGoodKind.Minecart:
                case ShopGoodKind.Extractor:
                case ShopGoodKind.StorageBox:
                case ShopGoodKind.Conveyor:
                case ShopGoodKind.Rail:
                case ShopGoodKind.Lever:
                case ShopGoodKind.Dock:
                case ShopGoodKind.Vendor:
                case ShopGoodKind.Unloader:
                case ShopGoodKind.Furnace:
                case ShopGoodKind.Caster:
                case ShopGoodKind.Combiner:
                case ShopGoodKind.Flattener:
                    if (inventory.Remove(ItemOf(good), 1) <= 0) return 0;
                    break;
                default:
                    UnityEngine.Debug.LogError($"[상점] {good.Kind} 를 팔 줄 모른다 — Sell 에 case 를 빠뜨렸다.");
                    return 0;
            }

            int payout = good.Resale;
            finances.Earn(payout);
            return payout;
        }

        /// <summary>장비 판매가 = 구매가의 70% (SPEC 7장). 받은 금액을 돌려준다.</summary>
        public int SellPickaxe(PickaxeTier tier)
        {
            if (!rack.Owns(tier)) return 0;
            int payout = PriceTable.PickaxeResale(tier);
            rack.Remove(tier);
            finances.Earn(payout);
            return payout;
        }

        // --- 대출 ---

        /// <summary>원하는 금액만큼 상환한다. 실제로 갚은 금액을 돌려준다.</summary>
        public int Repay(int amount) => finances.Repay(amount);

        public int RepayAll() => finances.Repay(finances.Debt);
    }
}
