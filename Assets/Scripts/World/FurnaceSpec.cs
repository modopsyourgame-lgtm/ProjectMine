using ProjectMine.Items;

namespace ProjectMine.World
{
    /// <summary>
    /// 2d-2 금속 종류. 용광로가 무엇을 녹이는지, 주조기·조합기가 무엇을 만드는지는
    /// 전부 이 하나로 갈린다 — ItemType(광석·주괴)은 여럿이어도 금속은 구리·철·금 셋뿐이다.
    /// 사금(GoldDust)도 금이다 — 용광로는 광종이 아니라 금속으로 잠긴다.
    /// </summary>
    public enum MetalKind { Copper, Iron, Gold }

    /// <summary>
    /// 용광로/주조기/조합기 등급표. 속도·용량·레시피를 담는 순수 데이터라 MonoBehaviour 가 아니다
    /// (ExtractorTier 와 같은 자리). **합금 이름·레시피를 바꾸려면 여기 한 곳만 고치면 된다**
    /// (SPEC 16장 "이름은 임시 — 나중에 한 곳에서 관리" 요구사항).
    /// </summary>
    public static class FurnaceSpec
    {
        // --- 용광로 ---

        /// <summary>광석 투입 버퍼. 추출기와 같은 자리(1칸 x 스택 100) — 슬롯이 하나라 다른 광종은 자연히 거부된다.</summary>
        public const int OreCapacity = Inventory.StackSize;

        /// <summary>녹은 금속 저장량. 아이템이 아니라 그냥 정수 카운트다(컨베이어·인벤으로 옮길 수 없다).</summary>
        public const int MoltenCapacity = 100;

        /// <summary>
        /// 초당 녹이는 광석 개수. 벨트(2/s)보다 느려야 용광로가 병목이 된다 —
        /// 12장이 "벨트는 절대 병목이 되면 안 된다" 고 정한 것과 같은 논리를 거꾸로 적용한다:
        /// 2d-2 부터는 가공 단계 자체가 새 병목이어야 자연스럽다.
        /// </summary>
        public const float MeltRate = 0.5f;

        // --- 주조기 / 조합기 ---

        /// <summary>주괴·합금 출력 버퍼. 용광로 광석 버퍼와 같은 자리.</summary>
        public const int OutputCapacity = Inventory.StackSize;

        /// <summary>초당 만드는 주괴 개수. 용광로(0.5/s)보다 빨라야 주조기가 병목이 되지 않는다 — 병목은 늘 용광로다.</summary>
        public const float CastRate = 1f;

        /// <summary>초당 만드는 합금 개수. 붙은 두 용광로가 이미 각자 0.5/s 로 병목이라 조합기 자체는 병목이 될 이유가 없다.</summary>
        public const float CombineRate = 1f;

        // --- 금속 ↔ 아이템 ---

        /// <summary>이 광석/사금이 어느 금속인가. 광석이 아니면 null.</summary>
        public static MetalKind? MetalOf(ItemType oreOrDust)
        {
            switch (oreOrDust)
            {
                case ItemType.CopperOre: return MetalKind.Copper;
                case ItemType.IronOre: return MetalKind.Iron;
                case ItemType.GoldOre: return MetalKind.Gold;
                case ItemType.GoldDust: return MetalKind.Gold;
                default: return null;
            }
        }

        public static ItemType IngotOf(MetalKind metal)
        {
            switch (metal)
            {
                case MetalKind.Copper: return ItemType.CopperIngot;
                case MetalKind.Iron: return ItemType.IronIngot;
                case MetalKind.Gold: return ItemType.GoldIngot;
                default: return ItemType.None;
            }
        }

        /// <summary>주괴 아이템에서 금속을 되짚는다 — 주조기가 "지금 버퍼에 든 것과 같은 금속인가" 를 볼 때 쓴다.</summary>
        public static MetalKind? MetalOfIngot(ItemType ingot)
        {
            switch (ingot)
            {
                case ItemType.CopperIngot: return MetalKind.Copper;
                case ItemType.IronIngot: return MetalKind.Iron;
                case ItemType.GoldIngot: return MetalKind.Gold;
                default: return null;
            }
        }

        public static string DisplayName(MetalKind metal)
        {
            switch (metal)
            {
                case MetalKind.Copper: return "구리";
                case MetalKind.Iron: return "철";
                case MetalKind.Gold: return "금";
                default: return "?";
            }
        }

        /// <summary>
        /// 조합기 레시피. 서로 다른 두 금속 → 합금. 이름은 임시다(SPEC 16장) — 나중에 여기만 고치면 된다.
        /// 순서는 무관하다(구리+철 = 철+구리). 같은 금속끼리는 합금이 없다(None).
        /// </summary>
        public static ItemType AlloyOf(MetalKind a, MetalKind b)
        {
            if (a == b) return ItemType.None;
            if ((a == MetalKind.Copper && b == MetalKind.Iron) || (a == MetalKind.Iron && b == MetalKind.Copper))
                return ItemType.AlloyCopperIron;
            if ((a == MetalKind.Copper && b == MetalKind.Gold) || (a == MetalKind.Gold && b == MetalKind.Copper))
                return ItemType.AlloyCopperGold;
            if ((a == MetalKind.Iron && b == MetalKind.Gold) || (a == MetalKind.Gold && b == MetalKind.Iron))
                return ItemType.AlloyIronGold;
            return ItemType.None;
        }
    }
}
