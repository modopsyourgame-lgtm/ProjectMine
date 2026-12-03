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
    /// SPEC 4장: 곡괭이 3티어만 판다 (이후 설치물·장비가 카탈로그에 늘었다).
    /// 광산 입구 확장(ATV 크기 → 트럭 크기)은 카탈로그 상품이 아니라 별도 행이다 — 아래 "광산 입구 확장" 절.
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
        /// 이 종류의 차량이 땅에 설치돼 있는가 (3단계). 차량 실체는 VehicleYard 가 쥐고 있고 Economy 는 World 를 모르므로 <see cref="CartPlaced"/> 와 같은 방식의 콜백이다.
        /// 종류당 한 대 — 인벤에 있든 설치돼 있든 더 못 산다. 콜백이 없으면(순수 클래스 테스트) 설치된 차량이 없는 것으로 본다.
        /// </summary>
        public Func<VehicleKind, bool> VehiclePlaced { get; set; }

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
                case ShopGoodKind.Vehicle: return ItemDatabase.ItemOf((VehicleKind)good.Variant);
                default: return ItemType.None;
            }
        }

        /// <summary>지금 몇 개 갖고 있는가 (인벤 기준). 곡괭이는 0 또는 1, 수레·차량은 인벤 + 설치된 것 (0 또는 1).</summary>
        public int OwnedCount(in ShopGood good)
        {
            switch (good.Kind)
            {
                case ShopGoodKind.Pickaxe:
                    return rack.Owns((PickaxeTier)good.Variant) ? 1 : 0;
                case ShopGoodKind.Minecart:
                    return inventory.TotalCount(ItemType.Minecart) + (CartPlaced != null && CartPlaced() ? 1 : 0);
                case ShopGoodKind.Vehicle:
                    // 수레와 같은 "한 대뿐" — 인벤에 든 것 + 땅에 설치된 것. 세 종류(ATV 61 · 소형 트럭 62 · 대형 트럭 63) 모두 인벤 아이템이 있다 —
                    // None 가드는 방어용이다(ItemOf 가 비면 인벤에 셀 것이 없다).
                    return (ItemOf(good) != ItemType.None ? inventory.TotalCount(ItemOf(good)) : 0)
                           + (VehiclePlaced != null && VehiclePlaced((VehicleKind)good.Variant) ? 1 : 0);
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
                    case ShopGoodKind.Vehicle:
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

        /// <summary>
        /// 팔 수 있는가. 수레·차량은 **인벤에 든 것만** — 설치된 것은 철거 모드(X)로 걷어 (차량은 내용물까지) 인벤으로 되돌린 뒤에 판다.
        /// 땅에 놓인 차량이 소리 없이 사라지면 안 된다.
        /// </summary>
        public bool CanSell(in ShopGood good)
        {
            if (good.Kind == ShopGoodKind.Minecart) return inventory.TotalCount(ItemType.Minecart) > 0;
            if (good.Kind == ShopGoodKind.Vehicle)
            {
                var item = ItemOf(good);
                return item != ItemType.None && inventory.TotalCount(item) > 0;
            }
            return OwnedCount(good) > 0;
        }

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
                case ShopGoodKind.Vehicle:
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

        // --- 광산 입구 확장 ---
        //
        // 입구 확장(ATV 크기 → 트럭 크기)은 인벤 아이템이 아니라 **지형을 판 것**이라 ShopCatalog.All(전부 "인벤 슬롯 1개를 쓰고 70% 로 팔리는 장비")에 넣지 않는다 —
        // 그 가정에 기대는 테스트(구매 버튼·재판매·슬롯 수)가 깨지고, 되팔 수도 없다. 별도 행 (ShopView 의 "광산 입구") 과 아래 API 가 이 상품의 전부다.
        // Economy 는 World 를 모르므로 월드 쪽 판단은 콜백으로 받는다 (CartPlaced 와 같은 방식, GameBootstrap 이 잇는다).
        // 콜백이 없으면 (콜백 없이 만든 순수 클래스 테스트) 입구는 1단계 그대로고 아무것도 못 산다 — null 에 안전하다.

        /// <summary>지금 입구 단계 (1~3, <c>VoxelWorld.EntranceStage</c>). 콜백이 없으면 1.</summary>
        public Func<int> EntranceStage { get; set; }

        /// <summary>
        /// 그 단계를 지금 사면 월드가 거부하는 이유 — **미리보기**다 (지형을 안 판다). 거부가 아니면 null.
        /// 상점 UI 가 버튼 옆 안내를 그리려고 부른다 (설치물이 있다 / 광맥이 있다 / 인벤이 가득 차서 광석을 받을 수 없다 ...). 콜백이 없으면 null.
        /// </summary>
        public Func<int, string> EntranceBlockReason { get; set; }

        /// <summary>
        /// 그 단계로 입구를 **실제로 판다**. 거부 사유를 돌려주고 (지형·광석 불변), 성공이면 null. 돈은 여기서 안 만진다 — <see cref="TryBuyEntrance(int, out string)"/> 가
        /// 돈을 확인한 뒤 이걸 부르고, 성공했을 때만 차감한다.
        /// </summary>
        public Func<int, string> ExpandEntrance { get; set; }

        /// <summary>입구를 샀을 때 (또는 치트가 팠을 때 <see cref="NotifyEntranceChanged"/>). 열려 있는 상점 UI 가 듣고 새로 그린다.</summary>
        public event Action EntranceChanged;

        public void NotifyEntranceChanged() => EntranceChanged?.Invoke();

        public int CurrentEntranceStage => EntranceStage != null ? EntranceStage() : EntranceStages.First;

        /// <summary>다음에 살 수 있는 단계 (현재 + 1). 마지막 단계까지 샀으면 0.</summary>
        public int NextEntranceStage
        {
            get
            {
                int current = CurrentEntranceStage;
                return current < EntranceStages.Last ? current + 1 : 0;
            }
        }

        public static int EntrancePrice(int stage) => EntranceStages.Price(stage);

        /// <summary>
        /// 왜 못 사는가 (짧은 문구). 살 수 있으면 null. 순서: 단계 번호 → 이미 보유 → 앞 단계 → **돈** → **월드 사유**.
        /// 돈을 월드보다 먼저 본다 — 상점이 돈을 확인한 뒤에야 월드에 묻는다 (월드가 거부하면 돈은 안 빠진다).
        /// </summary>
        public string EntranceBuyBlock(int stage)
        {
            if (!EntranceStages.IsExpandable(stage)) return EntranceUnavailable;
            int current = CurrentEntranceStage;
            if (current >= stage) return EntranceOwned;
            if (stage > current + 1) return EntranceNeedsPrevious;
            if (finances.Money < EntranceStages.Price(stage)) return EntranceNoMoney;
            if (ExpandEntrance == null) return EntranceUnavailable;
            return EntranceBlockReason?.Invoke(stage);
        }

        public const string EntranceOwned = "보유 중";
        public const string EntranceNeedsPrevious = "앞 단계 필요";
        public const string EntranceNoMoney = "돈 부족";
        public const string EntranceUnavailable = "입구를 넓힐 수 없다";

        public bool CanBuyEntrance(int stage) => EntranceBuyBlock(stage) == null;

        /// <summary>다음 단계를 산다. <see cref="TryBuyEntrance(int, out string)"/> 의 짧은 길.</summary>
        public bool TryBuyEntrance(out string reason) => TryBuyEntrance(NextEntranceStage, out reason);

        /// <summary>
        /// 입구를 그 단계로 넓힌다. 순서: 단계·보유·순서 → **돈 확인** → 월드가 판다 (거부하면 사유를 돌려주고 **돈은 안 빠진다**) → 성공하면 **그때** 차감.
        /// 성공이면 true 와 reason = null, 아니면 false 와 한국어 사유. 광석이 나오면 월드 쪽이 인벤에 넣는다 (굴착·평탄화와 같은 회계).
        /// </summary>
        public bool TryBuyEntrance(int stage, out string reason)
        {
            reason = null;
            if (!EntranceStages.IsExpandable(stage)) { reason = EntranceUnavailable; return false; }

            int current = CurrentEntranceStage;
            if (current >= stage) { reason = EntranceOwned; return false; }
            if (stage > current + 1) { reason = EntranceNeedsPrevious; return false; }

            int price = EntranceStages.Price(stage);
            if (finances.Money < price) { reason = EntranceNoMoney; return false; }
            if (ExpandEntrance == null) { reason = EntranceUnavailable; return false; }

            reason = ExpandEntrance(stage);
            if (reason != null) return false;   // 월드가 거부했다 — 돈은 아직 안 빠졌다

            if (!finances.TrySpend(price))
            {
                // 위에서 확인했고 월드 쪽은 돈을 안 만진다 — 일어날 수 없다. 일어나면 이미 판 지형을 되돌릴 길이 없으니 크게 알린다.
                UnityEngine.Debug.LogError($"[상점] 입구 {stage}단계를 팠는데 돈이 모자라 차감하지 못했다 (소지금 {finances.Money}, 가격 {price}) — 확인과 차감 사이에 돈이 바뀌었다.");
            }
            EntranceChanged?.Invoke();
            return true;
        }

        // --- 대출 ---

        /// <summary>원하는 금액만큼 상환한다. 실제로 갚은 금액을 돌려준다.</summary>
        public int Repay(int amount) => finances.Repay(amount);

        public int RepayAll() => finances.Repay(finances.Debt);
    }
}
