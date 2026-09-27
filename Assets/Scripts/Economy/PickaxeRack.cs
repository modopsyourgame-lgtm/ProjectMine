using System;
using System.Collections.Generic;
using ProjectMine.Items;
using ProjectMine.Voxel;

namespace ProjectMine.Economy
{
    /// <summary>
    /// 장착 곡괭이.
    ///
    /// SPEC 1장 루프가 "사금 -> 곡괭이 -> 굴착 -> 판매 -> 상위 곡괭이" 이므로
    /// 시작 시에는 **아무 곡괭이도 없다.** 사금을 팔아 나무 곡괭이(100)를 사는 게 첫 관문이다.
    ///
    /// **보유는 인벤에서 파생한다.** 곡괭이가 인벤 아이템(ItemType.WoodPickaxe 등)이 되면서
    /// "가졌나" 의 원천은 인벤 하나뿐이다. 여기 따로 목록을 두면 팔거나 상자에 넣을 때마다 두 곳이
    /// 어긋난다. 이 클래스에 남은 자체 상태는 **장착 중인 티어** 하나다 — 인벤에는 "어느 곡괭이를
    /// 들었는가" 가 없기 때문이다 (핫바 선택은 광석 칸으로 옮겨도 장착이 풀리지 않는다, SPEC 13장).
    ///
    /// 장착 곡괭이가 인벤에서 사라지면(판매·상자로 옮김) 남은 것 중 최선을 다시 장착하고,
    /// 하나도 없으면 맨손이 된다.
    /// </summary>
    public class PickaxeRack
    {
        Inventory inventory;

        /// <summary>장착 중인 곡괭이. 하나도 없으면 null.</summary>
        public PickaxeTier? Equipped { get; private set; }

        public bool HasAny => Equipped.HasValue;

        public event Action Changed;

        public PickaxeRack() { }

        public PickaxeRack(Inventory inventory)
        {
            Bind(inventory);
        }

        /// <summary>보유의 원천이 될 인벤. 인벤이 바뀌면 장착이 아직 유효한지 다시 본다.</summary>
        public void Bind(Inventory source)
        {
            if (inventory != null) inventory.Changed -= OnInventoryChanged;
            inventory = source;
            if (inventory != null) inventory.Changed += OnInventoryChanged;
            OnInventoryChanged();
        }

        /// <summary>인벤이 물려 있는가. Shop 이 안 물린 랙을 받으면 자기 인벤을 물려 준다.</summary>
        public bool IsBound => inventory != null;

        public bool Owns(PickaxeTier tier) =>
            inventory != null && inventory.TotalCount(ItemDatabase.ItemOf(tier)) > 0;

        /// <summary>
        /// 산 곡괭이는 인벤에 들어가고 즉시 장착한다. 인벤에 자리가 없으면 false (상점이 환불한다).
        /// 이미 가진 티어면 아무 일도 없다 — 곡괭이는 티어당 하나다.
        /// </summary>
        public bool Add(PickaxeTier tier)
        {
            if (inventory == null || Owns(tier)) return false;
            if (inventory.Add(ItemDatabase.ItemOf(tier), 1) <= 0) return false;
            Equipped = tier;
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 팔면 인벤에서 빠진다. 장착 중이던 걸 팔면 남은 것 중 가장 좋은 걸 자동 장착하고,
        /// 하나도 안 남으면 맨손이 된다.
        /// </summary>
        public bool Remove(PickaxeTier tier)
        {
            if (inventory == null || !Owns(tier)) return false;
            inventory.Remove(ItemDatabase.ItemOf(tier), 1);   // Changed → OnInventoryChanged 가 재장착까지 한다
            return true;
        }

        public void Equip(PickaxeTier tier)
        {
            if (!Owns(tier) || Equipped == tier) return;
            Equipped = tier;
            Changed?.Invoke();
        }

        /// <summary>
        /// 세이브 복원·테스트 전용. 인벤에 없는 티어는 넣어 주고 장착만 맞춘다.
        /// Add() 로 되돌리면 "산 곡괭이는 즉시 장착" 규칙 때문에 장착 상태가 저장된 것과 달라진다.
        /// </summary>
        public void Restore(IEnumerable<PickaxeTier> tiers, PickaxeTier? equip)
        {
            if (inventory != null && tiers != null)
                foreach (var t in tiers)
                    if (!Owns(t)) inventory.Add(ItemDatabase.ItemOf(t), 1);

            Equipped = equip.HasValue && Owns(equip.Value) ? equip : BestOwned();
            Changed?.Invoke();
        }

        /// <summary>장착 곡괭이가 인벤에서 사라졌으면 남은 것 중 최선으로.</summary>
        void OnInventoryChanged()
        {
            if (Equipped.HasValue && Owns(Equipped.Value)) return;
            var best = BestOwned();
            if (best == Equipped) return;
            Equipped = best;
            Changed?.Invoke();
        }

        PickaxeTier? BestOwned()
        {
            PickaxeTier? best = null;
            foreach (PickaxeTier t in Enum.GetValues(typeof(PickaxeTier)))
                if (Owns(t) && (!best.HasValue || t > best.Value)) best = t;
            return best;
        }

        public IEnumerable<PickaxeTier> AllTiers()
        {
            foreach (PickaxeTier t in Enum.GetValues(typeof(PickaxeTier))) yield return t;
        }

        public override string ToString() =>
            Equipped.HasValue ? $"장착 {PriceTable.DisplayName(Equipped.Value)}" : "맨손";
    }
}
