using NUnit.Framework;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>SPEC 5장: 플레이어 인벤 18칸(핫바 9 + 본 격자 9), 스택 100, 최대 1,800개.</summary>
    public class InventoryTests
    {
        [Test]
        public void SPEC_규격대로_18칸_스택100_최대1800개다()
        {
            var inv = Inventory.CreatePlayer();
            Assert.AreEqual(9, Inventory.HotbarSlotCount);
            Assert.AreEqual(18, Inventory.PlayerSlotCount);
            Assert.AreEqual(18, inv.SlotCount, "플레이어 인벤은 핫바 9 + 본 격자 9 여야 한다");
            Assert.AreEqual(9, inv.HotbarCount, "앞 9칸이 핫바여야 한다");
            Assert.AreEqual(100, Inventory.StackSize);
            Assert.AreEqual(1800, inv.Capacity);

            var cart = new Inventory(Inventory.MinecartSlotCount);
            Assert.Less(inv.Capacity, cart.Capacity, "주머니가 수레(2,000)보다 크면 수레 왕복의 이유가 사라진다 (SPEC 4-1·5)");
            Debug.Log($"[검증] 플레이어 인벤 {inv.SlotCount}칸 (핫바 {inv.HotbarCount}) x 스택 {Inventory.StackSize} = {inv.Capacity:N0}개 < 수레 {cart.Capacity:N0}개");
        }

        [Test]
        public void 광산수레_인벤은_20칸_2000개다()
        {
            var cart = new Inventory(Inventory.MinecartSlotCount);
            Debug.Log($"[검증] 광산수레 인벤 {cart.SlotCount}칸 x 스택 {Inventory.StackSize} = {cart.Capacity:N0}개");

            Assert.AreEqual(20, cart.SlotCount);
            Assert.AreEqual(0, cart.HotbarCount, "수레에는 핫바(회색 0) 규칙이 없다");
            Assert.AreEqual(2000, cart.Capacity);
            Assert.AreEqual(2000, cart.Add(ItemType.CopperOre, 5000), "용량만큼만 들어가야 한다");
            Assert.AreEqual(20, cart.UsedSlots());
        }

        [Test]
        public void 스택_100_경계에서_다음_칸으로_넘어간다()
        {
            var inv = Inventory.CreatePlayer();

            Assert.AreEqual(99, inv.Add(ItemType.CopperOre, 99));
            Assert.AreEqual(1, inv.UsedSlots(), "99개는 한 칸에 들어가야 한다");
            Assert.AreEqual(99, inv.GetSlot(0).Count);

            // 딱 100 을 채운다
            Assert.AreEqual(1, inv.Add(ItemType.CopperOre, 1));
            Assert.AreEqual(100, inv.GetSlot(0).Count);
            Assert.AreEqual(1, inv.UsedSlots(), "100개까지는 여전히 한 칸이어야 한다");

            // 101번째부터 다음 칸
            Assert.AreEqual(1, inv.Add(ItemType.CopperOre, 1));
            Assert.AreEqual(2, inv.UsedSlots(), "100 을 넘으면 다음 칸이 열려야 한다");
            Assert.AreEqual(100, inv.GetSlot(0).Count);
            Assert.AreEqual(1, inv.GetSlot(1).Count);

            Debug.Log($"[검증] 스택 경계 통과 후 인벤\n        {inv}");
        }

        [Test]
        public void 한_번에_스택을_넘겨_넣으면_여러_칸에_나눠_담긴다()
        {
            var inv = Inventory.CreatePlayer();
            Assert.AreEqual(250, inv.Add(ItemType.IronOre, 250));

            Assert.AreEqual(100, inv.GetSlot(0).Count);
            Assert.AreEqual(100, inv.GetSlot(1).Count);
            Assert.AreEqual(50, inv.GetSlot(2).Count);
            Assert.AreEqual(3, inv.UsedSlots());
            Assert.AreEqual(250, inv.TotalCount(ItemType.IronOre));

            Debug.Log($"[검증] 250개 투입 결과\n        {inv}");
        }

        [Test]
        public void 종류가_다르면_칸을_따로_쓴다()
        {
            var inv = Inventory.CreatePlayer();
            inv.Add(ItemType.CopperOre, 10);
            inv.Add(ItemType.IronOre, 10);
            inv.Add(ItemType.GoldOre, 10);

            Assert.AreEqual(3, inv.UsedSlots());
            Assert.AreEqual(10, inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(10, inv.TotalCount(ItemType.IronOre));
            Assert.AreEqual(10, inv.TotalCount(ItemType.GoldOre));

            Debug.Log($"[검증] 3종 혼합\n        {inv}");
        }

        [Test]
        public void 빈_칸이_있으면_같은_종류의_기존_스택부터_채운다()
        {
            var inv = Inventory.CreatePlayer();
            inv.Add(ItemType.CopperOre, 90);
            inv.Add(ItemType.IronOre, 5);      // 1번 칸을 차지
            inv.Add(ItemType.CopperOre, 5);    // 0번 칸(90 -> 95)으로 들어가야 한다

            Assert.AreEqual(95, inv.GetSlot(0).Count);
            Assert.AreEqual(ItemType.IronOre, inv.GetSlot(1).Type);
            Assert.AreEqual(2, inv.UsedSlots());
        }

        [Test]
        public void 가득_차면_더_받지_못한다()
        {
            var inv = Inventory.CreatePlayer();
            Assert.AreEqual(inv.Capacity, inv.Add(ItemType.CopperOre, inv.Capacity));

            Assert.AreEqual(inv.Capacity, inv.TotalCount());
            Assert.AreEqual(inv.SlotCount, inv.UsedSlots());
            Assert.AreEqual(0, inv.RoomFor(ItemType.CopperOre));
            Assert.IsFalse(inv.CanAccept(ItemType.CopperOre, 1));
            Assert.AreEqual(0, inv.Add(ItemType.CopperOre, 1), "가득 찼는데 더 들어갔다");

            Debug.Log($"[검증] 최대 적재\n        {inv}\n        총 {inv.TotalCount()}개, 남은 자리 {inv.RoomFor(ItemType.CopperOre)}");
        }

        [Test]
        public void 칸이_다_찼으면_다른_종류는_아예_못_받는다()
        {
            var inv = Inventory.CreatePlayer();
            for (int i = 0; i < inv.SlotCount; i++) inv.Add(ItemType.CopperOre, 100);
            Assert.AreEqual(inv.SlotCount, inv.UsedSlots());

            Assert.AreEqual(0, inv.RoomFor(ItemType.IronOre), "빈 칸이 없으면 다른 종류는 0자리여야 한다");
            Assert.IsFalse(inv.CanAccept(ItemType.IronOre, 1));
        }

        [Test]
        public void 부분만_들어갈_수_있으면_들어간_만큼만_센다()
        {
            var inv = Inventory.CreatePlayer();
            inv.Add(ItemType.CopperOre, inv.Capacity - 5);

            Assert.AreEqual(5, inv.RoomFor(ItemType.CopperOre));
            Assert.IsTrue(inv.CanAccept(ItemType.CopperOre, 5));
            Assert.IsFalse(inv.CanAccept(ItemType.CopperOre, 6));
            Assert.AreEqual(5, inv.Add(ItemType.CopperOre, 10), "5자리에 10개를 넣으면 5개만 들어가야 한다");
            Assert.AreEqual(inv.Capacity, inv.TotalCount());
        }

        [Test]
        public void 내용이_바뀌면_Changed_가_발생한다()
        {
            var inv = Inventory.CreatePlayer();
            int fired = 0;
            inv.Changed += () => fired++;

            inv.Add(ItemType.CopperOre, 5);
            Assert.AreEqual(1, fired);

            inv.Add(ItemType.CopperOre, 0);   // 아무것도 안 들어감
            Assert.AreEqual(1, fired, "들어간 게 없으면 이벤트가 나면 안 된다");

            inv.Clear();
            Assert.AreEqual(2, fired);
        }
    }
}
