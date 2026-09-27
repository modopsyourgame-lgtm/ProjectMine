using System;

namespace ProjectMine.Items
{
    /// <summary>
    /// 인벤 사이에서 아이템을 옮긴다. 플레이어 인벤 ↔ 광산수레 인벤에 쓴다.
    ///
    /// 규칙 하나만 지키면 된다: **받는 쪽이 다 못 받으면 그만큼만 빼야 한다.**
    /// 먼저 빼고 나중에 넣으면 넘치는 분량이 사라진다.
    /// 그래서 항상 "넣은 만큼만 뺀다" 순서로 한다.
    /// </summary>
    public static class InventoryTransfer
    {
        /// <summary>
        /// from 에서 to 로 이 종류를 amount 개까지 옮긴다. 실제로 옮긴 개수를 돌려준다.
        /// </summary>
        public static int Move(Inventory from, Inventory to, ItemType type, int amount)
        {
            if (from == null || to == null || type == ItemType.None || amount <= 0) return 0;

            int available = Math.Min(amount, from.TotalCount(type));
            if (available <= 0) return 0;

            // 받는 쪽 자리를 먼저 본다. 넣은 만큼만 빼야 아이템이 증발하지 않는다.
            int moved = to.Add(type, available);
            if (moved > 0) from.Remove(type, moved);
            return moved;
        }

        /// <summary>이 종류를 전부 옮긴다.</summary>
        public static int MoveAll(Inventory from, Inventory to, ItemType type) =>
            Move(from, to, type, from == null ? 0 : from.TotalCount(type));

        /// <summary>
        /// 광석·사금을 전부 옮긴다. 옮긴 총 개수를 돌려준다.
        /// 곡괭이·설치물은 같은 인벤에 섞여 있어도 옮기지 않는다 — 상자·수레는 광석 저장소다(SPEC 4-1·11장).
        /// </summary>
        public static int MoveEverything(Inventory from, Inventory to)
        {
            int total = 0;
            foreach (var type in ItemDatabase.Ores)
                total += MoveAll(from, to, type);
            return total;
        }
    }
}
