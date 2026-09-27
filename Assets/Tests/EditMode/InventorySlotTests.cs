using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 슬롯 인벤의 규칙 — 핫바(칸 0~8)의 회색 0, 넣는 순서, 빼는 순서, 칸 이동(드래그), 빠른 이동(더블클릭).
    /// 씬 없이 순수 클래스로 돈다.
    /// </summary>
    public class InventorySlotTests
    {
        static Inventory Player() => Inventory.CreatePlayer();

        [Test]
        public void 새_인벤은_전부_빈_칸이다()
        {
            var inv = Player();
            for (int i = 0; i < inv.SlotCount; i++)
                Assert.IsTrue(inv.GetSlot(i).IsEmpty, $"{i}번 칸이 비어 있지 않다");
            Assert.AreEqual(0, inv.UsedSlots());
            Assert.AreEqual(0, inv.TotalCount());
            Debug.Log($"[검증] 새 인벤 {inv.SlotCount}칸 전부 빈 칸: {inv}");
        }

        [Test]
        public void 획득한_것은_빈_칸에_순서대로_들어간다()
        {
            var inv = Player();
            inv.Add(ItemType.CopperOre, 30);    // 0번
            inv.Add(ItemType.WoodPickaxe, 1);   // 1번
            inv.Add(ItemType.IronOre, 5);       // 2번
            inv.Add(ItemType.ConveyorStraight, 8);   // 3번
            inv.Add(ItemType.CopperOre, 10);    // 0번에 합쳐진다

            Debug.Log($"[검증] 넣는 순서 — 종류별 고정 자리가 없다\n        {inv}");
            Assert.AreEqual((ItemType.CopperOre, 40), (inv.GetSlot(0).Type, inv.GetSlot(0).Count));
            Assert.AreEqual(ItemType.WoodPickaxe, inv.GetSlot(1).Type);
            Assert.AreEqual(ItemType.IronOre, inv.GetSlot(2).Type);
            Assert.AreEqual(ItemType.ConveyorStraight, inv.GetSlot(3).Type);
            Assert.IsTrue(inv.GetSlot(4).IsEmpty);
        }

        [Test]
        public void 핫바_칸을_다_쓰면_회색_0이_남고_다시_넣으면_그_칸으로_간다()
        {
            var inv = Player();
            inv.SetSlot(3, ItemType.ConveyorMerge, 2);
            inv.SetSlot(9, ItemType.CopperOre, 5);   // 본 격자에 다른 것

            Assert.AreEqual(2, inv.TakeFromSlot(3, 2));
            var slot = inv.GetSlot(3);
            Assert.IsTrue(slot.IsReserved, "핫바 칸이 0 이 됐는데 종류가 안 남았다");
            Assert.AreEqual(ItemType.ConveyorMerge, slot.Type);
            Assert.IsFalse(slot.IsEmpty);
            Assert.AreEqual(1, inv.UsedSlots(), "회색 0 은 사용 칸이 아니다");

            // 다른 종류는 그 칸을 못 쓴다
            inv.Add(ItemType.GoldOre, 1);
            Assert.AreEqual(ItemType.ConveyorMerge, inv.GetSlot(3).Type, "회색 0 칸을 다른 종류가 덮었다");
            Assert.AreEqual(ItemType.GoldOre, inv.GetSlot(0).Type, "금은 첫 빈 칸(0번)으로 가야 한다");

            // 같은 종류는 그 칸으로 돌아온다 (상점 재구매)
            inv.Add(ItemType.ConveyorMerge, 7);
            Assert.AreEqual(7, inv.GetSlot(3).Count, "다시 산 것이 회색 0 칸으로 안 갔다");

            Debug.Log($"[검증] 회색 0 — 다 쓴 3번 칸이 종류를 남기고, 재구매가 그 칸으로 간다\n        {inv}");
        }

        [Test]
        public void 본_격자_칸은_0이_되면_빈_칸이다()
        {
            var inv = Player();
            inv.SetSlot(10, ItemType.CopperOre, 3);
            inv.Remove(ItemType.CopperOre, 3);
            Assert.IsTrue(inv.GetSlot(10).IsEmpty, "본 격자 칸은 회색 0 이 아니라 빈 칸이어야 한다");

            var box = new Inventory(Inventory.MinecartSlotCount);
            box.Add(ItemType.IronOre, 4);
            box.Remove(ItemType.IronOre, 4);
            Assert.IsTrue(box.GetSlot(0).IsEmpty, "상자·수레에는 회색 0 규칙이 없다");
        }

        [Test]
        public void 종류로_빼면_본_격자_뒤에서부터_빼고_핫바가_마지막이다()
        {
            var inv = Player();
            inv.SetSlot(2, ItemType.CopperOre, 50);    // 핫바
            inv.SetSlot(9, ItemType.CopperOre, 50);    // 본 격자
            inv.SetSlot(12, ItemType.CopperOre, 50);   // 본 격자 (더 뒤)

            inv.Remove(ItemType.CopperOre, 60);   // 12번 50 + 9번 10
            Assert.IsTrue(inv.GetSlot(12).IsEmpty);
            Assert.AreEqual(40, inv.GetSlot(9).Count);
            Assert.AreEqual(50, inv.GetSlot(2).Count, "핫바 칸이 먼저 줄었다 — 손에 든 것이 가장 오래 남아야 한다");

            inv.Remove(ItemType.CopperOre, 90);   // 9번 40 + 2번 50
            Assert.IsTrue(inv.GetSlot(9).IsEmpty);
            Assert.IsTrue(inv.GetSlot(2).IsReserved, "핫바 칸은 0 이 돼도 종류가 남는다");
            Assert.AreEqual(0, inv.TotalCount(ItemType.CopperOre));
            Debug.Log($"[검증] 빼는 순서 — 본 격자 뒤에서부터, 핫바는 마지막\n        {inv}");
        }

        [Test]
        public void 칸_지정으로_빼면_그_칸만_준다()
        {
            var inv = Player();
            inv.SetSlot(0, ItemType.ConveyorStraight, 3);
            inv.SetSlot(9, ItemType.ConveyorStraight, 50);

            Assert.AreEqual(1, inv.TakeFromSlot(0, 1));
            Assert.AreEqual(2, inv.GetSlot(0).Count, "고른 칸이 아니라 다른 칸에서 빠졌다");
            Assert.AreEqual(50, inv.GetSlot(9).Count);
            Assert.AreEqual(0, inv.TakeFromSlot(15, 1), "빈 칸에서 빼면 0 이어야 한다");
        }

        [Test]
        public void 자리_계산은_회색_0_칸을_다른_종류의_자리로_세지_않는다()
        {
            var inv = Player();
            for (int i = 0; i < inv.SlotCount; i++) inv.SetSlot(i, ItemType.CopperOre, 100);
            for (int i = 0; i < 9; i++) inv.TakeFromSlot(i, 100);   // 핫바 9칸이 전부 회색 0 (구리)

            Assert.AreEqual(900, inv.RoomFor(ItemType.CopperOre), "구리는 회색 0 구리 칸 9개 = 900 자리");
            Assert.AreEqual(0, inv.RoomFor(ItemType.IronOre), "철은 자리가 없어야 한다 — 회색 0 은 구리 전용");
            Assert.IsFalse(inv.CanAccept(ItemType.IronOre, 1));
            Assert.AreEqual(0, inv.Add(ItemType.IronOre, 1));
            Debug.Log($"[검증] 회색 0 과 자리 — 구리 {inv.RoomFor(ItemType.CopperOre)} / 철 {inv.RoomFor(ItemType.IronOre)}");
        }

        [Test]
        public void 칸_이동_네_규칙()
        {
            var inv = Player();
            inv.SetSlot(0, ItemType.CopperOre, 90);
            inv.SetSlot(9, ItemType.CopperOre, 30);
            inv.SetSlot(1, ItemType.IronOre, 5);
            inv.SetSlot(10, ItemType.GoldOre, 2);
            inv.SetSlot(2, ItemType.ConveyorMerge, 0);   // 회색 0
            inv.SetSlot(11, ItemType.StorageBox, 4);

            // 같은 종류 → 합치고 남는 건 출발 칸에
            Assert.IsTrue(inv.MoveSlot(9, 0));
            Assert.AreEqual(100, inv.GetSlot(0).Count);
            Assert.AreEqual(20, inv.GetSlot(9).Count);

            // 다른 종류(개수 > 0) → 맞바꾸기
            Assert.IsTrue(inv.MoveSlot(10, 1));
            Assert.AreEqual(ItemType.GoldOre, inv.GetSlot(1).Type);
            Assert.AreEqual(ItemType.IronOre, inv.GetSlot(10).Type);

            // 회색 0 위에 다른 것 → 덮어쓰기 (출발 칸은 비워진다)
            Assert.IsTrue(inv.MoveSlot(11, 2));
            Assert.AreEqual((ItemType.StorageBox, 4), (inv.GetSlot(2).Type, inv.GetSlot(2).Count));
            Assert.IsTrue(inv.GetSlot(11).IsEmpty);

            // 빈 칸 → 옮김 (출발 칸은 빈 칸 — 드래그로 핫바를 비우는 건 명시적 행동이다)
            Assert.IsTrue(inv.MoveSlot(0, 15));
            Assert.IsTrue(inv.GetSlot(0).IsEmpty, "드래그로 꺼낸 핫바 칸은 빈 칸이어야 한다 (회색 0 아님)");
            Assert.AreEqual(100, inv.GetSlot(15).Count);

            // 빈 칸에서 시작 → 아무 일 없음
            Assert.IsFalse(inv.MoveSlot(16, 3));
            Assert.IsFalse(inv.MoveSlot(3, 3));
            Debug.Log($"[검증] 칸 이동 — 합치기 / 맞바꾸기 / 덮어쓰기 / 옮기기\n        {inv}");
        }

        [Test]
        public void 회색_0_칸은_빈_칸으로_끌어내면_예약이_풀린다()
        {
            var inv = Player();
            inv.SetSlot(4, ItemType.ConveyorSplit, 0);
            inv.SetSlot(0, ItemType.CopperOre, 1);
            Assert.IsFalse(inv.MoveSlot(4, 0), "회색 0 은 물건이 없어 다른 물건 위로는 못 옮긴다");
            Assert.IsTrue(inv.MoveSlot(4, 12), "빈 칸으로 끌어내면 예약이 풀려야 한다");
            Assert.IsTrue(inv.GetSlot(4).IsEmpty);
            Assert.IsTrue(inv.GetSlot(12).IsEmpty, "회색 0 이 본 격자에 옮겨지면 안 된다 — 그냥 사라진다");
        }

        [Test]
        public void 회색_0_칸은_클릭으로_비우고_물건이_남은_칸은_클릭해도_그대로다()
        {
            var inv = Player();
            inv.SetSlot(2, ItemType.ConveyorMerge, 0);   // 회색 0
            inv.SetSlot(3, ItemType.IronOre, 5);
            inv.SetSlot(4, ItemType.GoldOre, 1);         // 1개 — 경계
            inv.SetSlot(5, ItemType.SteelPickaxe, 0);    // 회색 0 곡괭이
            int changes = 0;
            inv.Changed += () => changes++;

            Assert.IsTrue(inv.ClearReserved(2), "회색 0 칸이 안 비워졌다");
            Assert.IsTrue(inv.GetSlot(2).IsEmpty);
            Assert.IsFalse(inv.ClearReserved(3), "5개 남은 칸이 비워졌다");
            Assert.AreEqual((ItemType.IronOre, 5), (inv.GetSlot(3).Type, inv.GetSlot(3).Count));
            Assert.IsFalse(inv.ClearReserved(4), "1개 남은 칸이 비워졌다");
            Assert.AreEqual((ItemType.GoldOre, 1), (inv.GetSlot(4).Type, inv.GetSlot(4).Count));
            Assert.IsTrue(inv.ClearReserved(5), "회색 0 곡괭이 칸이 안 비워졌다");
            Assert.IsFalse(inv.ClearReserved(2), "이미 빈 칸은 아무 일도 없어야 한다");
            Assert.IsFalse(inv.ClearReserved(10), "빈 본 격자 칸");
            Assert.IsFalse(inv.ClearReserved(-1));
            Assert.IsFalse(inv.ClearReserved(inv.SlotCount));
            Assert.AreEqual(2, changes, "비운 두 번만 Changed 가 나야 한다 (거부는 이벤트 없음)");
            int changesFromClearing = changes;

            // 회색 0 을 비운 뒤 같은 종류를 넣으면 더는 그 칸으로 안 간다 — 예약이 풀렸다
            inv.Add(ItemType.ConveyorMerge, 3);
            Assert.AreEqual(ItemType.ConveyorMerge, inv.GetSlot(0).Type, "예약이 풀렸으니 첫 빈 칸(0번)으로 가야 한다");
            Assert.IsTrue(inv.GetSlot(2).IsEmpty);
            Debug.Log($"[검증] 회색 0 클릭 비우기 (ClearReserved) — 3번 병합·6번 강철 회색 0 은 비움, 4번 철 5·5번 금 1 은 그대로, " +
                      $"빈 칸·범위 밖은 false. 비우기 6회 호출에 Changed {changesFromClearing}회 (성공한 2회만)\n" +
                      $"        비운 뒤 병합 3개 추가 → 3번이 아니라 첫 빈 칸(1번)으로: {inv}");
        }

        [Test]
        public void 여러_종류를_한꺼번에_받을_수_있는지는_빈_칸을_나눠_세지_않는다()
        {
            var inv = Player();
            for (int i = 0; i < inv.SlotCount - 1; i++) inv.SetSlot(i, ItemType.IronOre, 100);   // 빈 칸 하나
            var boxAndOre = new List<Inventory.Slot>
            {
                new Inventory.Slot { Type = ItemType.StorageBox, Count = 1 },
                new Inventory.Slot { Type = ItemType.CopperOre, Count = 30 },
            };

            bool oneEmpty = inv.CanAcceptAll(boxAndOre);
            bool eachAlone = inv.CanAccept(ItemType.StorageBox, 1) && inv.CanAccept(ItemType.CopperOre, 30);

            inv.SetSlot(inv.SlotCount - 2, ItemType.None, 0);   // 빈 칸 둘
            bool twoEmpty = inv.CanAcceptAll(boxAndOre);

            inv.SetSlot(inv.SlotCount - 2, ItemType.CopperOre, 80);   // 구리 칸(여유 20) + 빈 칸 하나 → 상자가 빈 칸을 쓰고 구리 30 은 20 만 들어간다
            int totalBefore = inv.TotalCount();
            bool copperRoomOnly = inv.CanAcceptAll(boxAndOre);

            Debug.Log($"[검증] CanAcceptAll — 상자 1 + 구리 30\n" +
                      $"        빈 칸 1: 한꺼번에={oneEmpty} (종류별 따로 물으면 {eachAlone} — 빈 칸 하나를 둘이 같이 센다)\n" +
                      $"        빈 칸 2: {twoEmpty}\n" +
                      $"        구리 80 칸 + 빈 칸 1: {copperRoomOnly} (상자는 빈 칸, 구리 30 은 여유 20 뿐이라 안 된다)\n" +
                      $"        검사 뒤 인벤 총량 {inv.TotalCount()} (변하면 안 된다)");

            Assert.IsFalse(oneEmpty, "빈 칸 하나에 두 종류가 다 들어간다고 한다");
            Assert.IsTrue(eachAlone, "따로 물으면 둘 다 된다고 답해야 이 테스트가 의미 있다");
            Assert.IsTrue(twoEmpty);
            Assert.IsFalse(copperRoomOnly);
            Assert.AreEqual(totalBefore, inv.TotalCount(), "검사가 인벤을 바꿨다");
        }

        [Test]
        public void 빠른_이동은_핫바와_본_격자_사이를_오간다()
        {
            var inv = Player();
            inv.SetSlot(12, ItemType.ExtractorPortable, 2);
            inv.SetSlot(4, ItemType.GoldDust, 9);
            inv.SetSlot(5, ItemType.CopperOre, 95);
            inv.SetSlot(13, ItemType.CopperOre, 10);

            Assert.IsTrue(inv.QuickMove(12));   // 본 격자 → 핫바 첫 빈 칸(0)
            Assert.AreEqual(ItemType.ExtractorPortable, inv.GetSlot(0).Type);
            Assert.IsTrue(inv.GetSlot(12).IsEmpty);

            Assert.IsTrue(inv.QuickMove(4));    // 핫바 → 본 격자 첫 빈 칸(9)
            Assert.AreEqual(ItemType.GoldDust, inv.GetSlot(9).Type);
            Assert.IsTrue(inv.GetSlot(4).IsEmpty);

            Assert.IsTrue(inv.QuickMove(13));   // 구리 10 → 핫바 5번 구리 95 에 5 합치고 남은 5 는 빈 핫바 칸으로
            Assert.AreEqual(100, inv.GetSlot(5).Count);
            Assert.AreEqual((ItemType.CopperOre, 5), (inv.GetSlot(1).Type, inv.GetSlot(1).Count));
            Assert.IsTrue(inv.GetSlot(13).IsEmpty);

            Assert.IsFalse(inv.QuickMove(16), "빈 칸은 아무 일도 없다");
            Debug.Log($"[검증] 빠른 이동\n        {inv}");
        }

        [Test]
        public void 빠른_이동은_자리가_없으면_아무_일도_없다()
        {
            var inv = Player();
            for (int i = 0; i < 9; i++) inv.SetSlot(i, ItemType.IronOre, 100);   // 핫바 만석
            inv.SetSlot(9, ItemType.GoldOre, 3);
            Assert.IsFalse(inv.QuickMove(9));
            Assert.AreEqual(3, inv.GetSlot(9).Count);
        }

        [Test]
        public void 복원은_핫바의_회색_0을_살리고_본_격자의_0은_비운다()
        {
            var inv = Player();
            var types = new int[inv.SlotCount];
            var counts = new int[inv.SlotCount];
            types[2] = (int)ItemType.ConveyorMerge; counts[2] = 0;    // 핫바 회색 0
            types[11] = (int)ItemType.CopperOre; counts[11] = 0;      // 본 격자 0 → 빈 칸
            types[12] = (int)ItemType.GoldOre; counts[12] = 7;
            inv.Restore(types, counts);

            Assert.IsTrue(inv.GetSlot(2).IsReserved, "핫바 회색 0 이 복원되지 않았다");
            Assert.IsTrue(inv.GetSlot(11).IsEmpty, "본 격자의 0 은 빈 칸이어야 한다");
            Assert.AreEqual(7, inv.GetSlot(12).Count);

            var cart = new Inventory(Inventory.MinecartSlotCount);
            cart.Restore(new[] { (int)ItemType.IronOre, (int)ItemType.GoldOre }, new[] { 0, 5 });
            Assert.IsTrue(cart.GetSlot(0).IsEmpty, "수레는 회색 0 없이 예전 규칙 그대로여야 한다");
            Assert.AreEqual(5, cart.GetSlot(1).Count);
            Debug.Log($"[검증] 복원 — 핫바 회색 0 유지 / 본 격자·수레 0 은 빈 칸\n        {inv}\n        {cart}");
        }
    }
}
