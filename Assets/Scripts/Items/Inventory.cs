using System;
using System.Collections.Generic;

namespace ProjectMine.Items
{
    /// <summary>
    /// 칸(슬롯) 기반 저장소. 플레이어 인벤·광산수레·상자·추출기가 같은 클래스를 쓴다.
    ///
    /// **플레이어 인벤은 핫바를 포함한다** (SPEC 5·13장). 칸 0~8 이 핫바고 나머지가 본 격자다.
    /// 마인크래프트와 같은 모양이다 — 핫바 칸에 실제 아이템이 들어 있고, 광석·곡괭이·설치물이
    /// 한 인벤에 섞인다. 종류별 고정 자리는 없다: 획득한 것이 빈 칸에 순서대로 들어간다.
    ///
    /// **핫바의 "회색 0".** 핫바 칸의 물건을 다 써서 0개가 되면 칸은 비워지지 않고 종류를 남긴다
    /// (<see cref="Slot.IsReserved"/>). 상점에서 다시 사면 그 칸으로 들어가고, 다른 종류가 그 칸을
    /// 자동으로 채우지 않는다. 플레이어가 드래그로 덮어쓰거나 끌어내거나, TAB 인벤에서 그 칸을 한 번 클릭하면
    /// (<see cref="ClearReserved"/>) 그때 비워진다.
    /// 이 규칙은 <see cref="HotbarCount"/> 가 0 보다 큰 인벤(플레이어)에만 있다 — 상자·수레·추출기는
    /// 0 이 되면 그냥 빈 칸이다.
    ///
    /// MonoBehaviour 가 아니라 순수 클래스다. 테스트에서 씬 없이 돌릴 수 있다.
    /// </summary>
    public class Inventory
    {
        /// <summary>핫바 칸 수. 숫자키 1~9 와 1:1.</summary>
        public const int HotbarSlotCount = 9;

        /// <summary>
        /// 플레이어 인벤 칸 수 = 핫바 9 + 본 격자 9 (9폭 한 줄) = 18칸, 1,800개.
        ///
        /// 인벤에 드는 종류가 17가지(광석 4, 곡괭이 3, 상자, 추출기 3, 컨베이어 6)라 예전 10칸으로는
        /// 종류 하나에 한 칸씩 주고도 모자란다. 그렇다고 27칸(2,700개)으로 가면 주머니가 광산수레(2,000개)보다
        /// 커져 SPEC 4-1·5 의 "인벤 꽉 차면 수레로 왕복" 이 무너진다. 18칸이면 종류가 다 들어가고
        /// 광석만 채워도 1,800 < 2,000 이라 수레가 여전히 더 크다. 근거는 DEVLOG 2026-09-15 항목.
        /// </summary>
        public const int PlayerSlotCount = HotbarSlotCount + 9;   // 18

        public const int StackSize = 100;

        /// <summary>광산수레·상자 칸 수 (SPEC 4-1 광산수레). 스택 100 x 20칸 = 2,000개.</summary>
        public const int MinecartSlotCount = 20;

        /// <summary>이 인벤의 칸 수. 만들 때 정해지고 바뀌지 않는다.</summary>
        public int SlotCount { get; }

        /// <summary>앞에서부터 몇 칸이 핫바인가. 0 이면 핫바 규칙(회색 0)이 없는 보통 저장소다.</summary>
        public int HotbarCount { get; }

        /// <summary>이 인벤이 담을 수 있는 총 개수.</summary>
        public int Capacity => SlotCount * StackSize;

        public struct Slot
        {
            public ItemType Type;
            public int Count;

            /// <summary>진짜 빈 칸. 아무 종류나 들어갈 수 있다.</summary>
            public bool IsEmpty => Type == ItemType.None;

            /// <summary>종류만 남고 개수가 0 인 핫바 칸 ("회색 0"). 같은 종류만 들어간다.</summary>
            public bool IsReserved => Type != ItemType.None && Count <= 0;

            /// <summary>실제로 물건이 있는가.</summary>
            public bool HasItem => Type != ItemType.None && Count > 0;

            public int Room => IsEmpty ? StackSize : StackSize - Count;
        }

        readonly Slot[] slots;

        public Inventory(int slotCount = PlayerSlotCount, int hotbarCount = 0)
        {
            if (slotCount <= 0) slotCount = PlayerSlotCount;
            SlotCount = slotCount;
            HotbarCount = Math.Max(0, Math.Min(hotbarCount, slotCount));
            slots = new Slot[slotCount];
        }

        /// <summary>플레이어 인벤. 핫바 9칸 + 본 격자.</summary>
        public static Inventory CreatePlayer() => new Inventory(PlayerSlotCount, HotbarSlotCount);

        /// <summary>내용이 바뀔 때마다 발생. UI 가 이걸 듣고 다시 그린다.</summary>
        public event Action Changed;

        public Slot GetSlot(int index) => slots[index];

        public bool IsHotbarIndex(int index) => index >= 0 && index < HotbarCount;

        public int TotalCount(ItemType type)
        {
            int n = 0;
            for (int i = 0; i < SlotCount; i++)
                if (slots[i].Type == type) n += slots[i].Count;
            return n;
        }

        public int TotalCount()
        {
            int n = 0;
            for (int i = 0; i < SlotCount; i++) n += slots[i].Count;
            return n;
        }

        /// <summary>물건이 든 칸 수. 회색 0 칸은 세지 않는다 (물건이 없다).</summary>
        public int UsedSlots()
        {
            int n = 0;
            for (int i = 0; i < SlotCount; i++)
                if (slots[i].HasItem) n++;
            return n;
        }

        /// <summary>
        /// 이 종류를 지금 몇 개까지 더 받을 수 있는가. 빈 칸과 같은 종류의 칸(회색 0 포함)만 센다 —
        /// 다른 종류의 회색 0 칸은 자리가 아니다.
        /// </summary>
        public int RoomFor(ItemType type)
        {
            if (type == ItemType.None) return 0;

            int room = 0;
            for (int i = 0; i < SlotCount; i++)
            {
                if (slots[i].IsEmpty) room += StackSize;
                else if (slots[i].Type == type) room += slots[i].Room;
            }
            return room;
        }

        /// <summary>amount 개가 전부 들어갈 자리가 있는가. 굴착 차단 판정에 쓴다.</summary>
        public bool CanAccept(ItemType type, int amount) => amount <= RoomFor(type);

        /// <summary>
        /// 여러 종류를 **한꺼번에** 다 받을 수 있는가. 종류마다 RoomFor 를 따로 물으면 빈 칸 하나를 두 종류가
        /// 같이 세어 거짓 양성이 난다 — 상자 1개 + 구리 30개가 빈 칸 하나에 다 들어간다고 답한다.
        /// 칸 배열의 사본 위에서 Add 와 같은 순서로 실제로 넣어 본다. 이 인벤은 바뀌지 않고 Changed 도 안 난다.
        /// 철거(설치물 1개 + 안에 든 것 전부)가 "전부 들어가거나 아예 안 하거나" 를 지키는 데 쓴다.
        /// </summary>
        public bool CanAcceptAll(IReadOnlyList<Slot> items)
        {
            if (items == null) return true;
            var scratch = (Slot[])slots.Clone();
            for (int k = 0; k < items.Count; k++)
            {
                var want = items[k];
                if (want.Type == ItemType.None || want.Count <= 0) continue;
                int remaining = want.Count;
                for (int i = 0; i < scratch.Length && remaining > 0; i++)
                {
                    if (scratch[i].Type != want.Type) continue;
                    int put = Math.Min(scratch[i].Room, remaining);
                    scratch[i].Count += put;
                    remaining -= put;
                }
                for (int i = 0; i < scratch.Length && remaining > 0; i++)
                {
                    if (!scratch[i].IsEmpty) continue;
                    int put = Math.Min(StackSize, remaining);
                    scratch[i] = new Slot { Type = want.Type, Count = put };
                    remaining -= put;
                }
                if (remaining > 0) return false;
            }
            return true;
        }

        /// <summary>물건이 든 칸의 (종류, 개수) 목록. 철거 때 내용물을 옮길 목록으로 쓴다.</summary>
        public List<Slot> Contents()
        {
            var list = new List<Slot>();
            for (int i = 0; i < SlotCount; i++)
                if (slots[i].HasItem) list.Add(slots[i]);
            return list;
        }

        /// <summary>
        /// 넣을 수 있는 만큼 넣고 실제로 들어간 개수를 돌려준다.
        ///
        /// 순서: (1) 같은 종류가 이미 있는 칸 — 핫바 먼저, 그다음 본 격자. 회색 0 칸도 여기 든다.
        ///       그래서 상점에서 다시 산 것이 "그 핫바 칸으로" 돌아간다.
        ///       (2) 빈 칸 — 앞(핫바)에서부터. 획득한 것은 빈 칸에 순서대로 들어간다.
        /// </summary>
        public int Add(ItemType type, int amount)
        {
            if (type == ItemType.None || amount <= 0) return 0;

            int remaining = amount;

            for (int i = 0; i < SlotCount && remaining > 0; i++)
            {
                if (slots[i].Type != type) continue;
                int put = Math.Min(slots[i].Room, remaining);
                slots[i].Count += put;
                remaining -= put;
            }

            for (int i = 0; i < SlotCount && remaining > 0; i++)
            {
                if (!slots[i].IsEmpty) continue;
                int put = Math.Min(StackSize, remaining);
                slots[i] = new Slot { Type = type, Count = put };
                remaining -= put;
            }

            int added = amount - remaining;
            if (added > 0) Changed?.Invoke();
            return added;
        }

        /// <summary>
        /// 이 종류를 amount 개까지 뺀다. 실제로 뺀 개수를 돌려준다.
        /// 뒤쪽 칸(본 격자)부터 비우고 핫바는 마지막이다 — 손에 든 것이 가장 오래 남는다.
        /// 핫바 칸이 0 이 되면 종류를 남긴다(회색 0). 본 격자 칸은 비워진다.
        /// </summary>
        public int Remove(ItemType type, int amount)
        {
            if (type == ItemType.None || amount <= 0) return 0;

            int remaining = amount;
            for (int i = SlotCount - 1; i >= 0 && remaining > 0; i--)
            {
                if (slots[i].Type != type || slots[i].Count <= 0) continue;

                int taken = Math.Min(slots[i].Count, remaining);
                slots[i].Count -= taken;
                remaining -= taken;
                if (slots[i].Count <= 0) Drain(i);
            }

            int removed = amount - remaining;
            if (removed > 0) Changed?.Invoke();
            return removed;
        }

        /// <summary>
        /// 특정 칸에서 amount 개까지 뺀다. 설치가 **고른 핫바 칸**에서 빼는 데 쓴다 —
        /// 종류로 빼면 본 격자의 같은 물건이 먼저 줄어서 손에 든 칸의 숫자가 안 움직인다.
        /// </summary>
        public int TakeFromSlot(int index, int amount)
        {
            if (index < 0 || index >= SlotCount || amount <= 0) return 0;
            if (slots[index].Count <= 0) return 0;

            int taken = Math.Min(slots[index].Count, amount);
            slots[index].Count -= taken;
            if (slots[index].Count <= 0) Drain(index);
            Changed?.Invoke();
            return taken;
        }

        /// <summary>0 이 된 칸의 뒤처리. 핫바는 종류를 남기고(회색 0) 나머지는 비운다.</summary>
        void Drain(int index)
        {
            if (IsHotbarIndex(index)) slots[index].Count = 0;
            else slots[index] = default;
        }

        /// <summary>
        /// 회색 0 칸을 빈 칸으로 만든다 — TAB 인벤이 열린 채 그 핫바 칸을 **한 번 클릭**했을 때.
        /// 물건이 남아 있는 칸(개수 1 이상)과 빈 칸은 건드리지 않는다. 회색 0 만이다.
        /// 빈 칸으로 끌어내는 것(<see cref="MoveSlot"/>)과 함께, 플레이어가 예약을 푸는 두 가지 명시적 행동이다.
        /// 게임 중 숫자키 선택은 <see cref="ProjectMine.World.Hotbar.Select"/> 라 여기를 지나지 않는다.
        /// </summary>
        public bool ClearReserved(int index)
        {
            if (index < 0 || index >= SlotCount) return false;
            if (!slots[index].IsReserved) return false;

            slots[index] = default;
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 칸 사이 이동 (드래그). 규칙은 넷뿐이다:
        /// - 대상이 빈 칸이거나 다른 종류의 회색 0 이면 **덮어쓴다** (출발 칸은 비워진다)
        /// - 같은 종류면 합친다. 넘치는 만큼은 출발 칸에 남는다
        /// - 다른 종류에 물건이 있으면 **맞바꾼다**
        /// - 출발 칸에 물건이 없거나 같은 칸이면 아무 일도 없다
        /// 드래그로 핫바 칸을 비우는 것은 플레이어의 명시적 행동이라 회색 0 을 남기지 않는다.
        /// </summary>
        public bool MoveSlot(int from, int to)
        {
            if (from == to) return false;
            if (from < 0 || from >= SlotCount || to < 0 || to >= SlotCount) return false;

            // 회색 0 칸을 빈 칸으로 끌어내면 예약이 풀린다 — 플레이어가 그 칸을 비우는 유일한 방법이다.
            if (slots[from].IsReserved)
            {
                if (!slots[to].IsEmpty) return false;
                slots[from] = default;
                Changed?.Invoke();
                return true;
            }
            if (!slots[from].HasItem) return false;

            var src = slots[from];
            var dst = slots[to];

            if (dst.IsEmpty || dst.IsReserved && dst.Type != src.Type)
            {
                slots[to] = src;
                slots[from] = default;
            }
            else if (dst.Type == src.Type)
            {
                int put = Math.Min(dst.Room, src.Count);
                if (put <= 0) return false;
                slots[to].Count += put;
                slots[from].Count -= put;
                if (slots[from].Count <= 0) slots[from] = default;
            }
            else
            {
                slots[to] = src;
                slots[from] = dst;
            }

            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 더블클릭 — 핫바 칸이면 본 격자로, 본 격자 칸이면 핫바로 옮긴다.
        /// 대상: 같은 종류에 여유 있는 칸 → 같은 종류의 회색 0 칸 → 빈 칸. 없으면 아무 일도 없다.
        /// </summary>
        public bool QuickMove(int index)
        {
            if (index < 0 || index >= SlotCount || HotbarCount <= 0) return false;
            if (!slots[index].HasItem) return false;

            int lo = IsHotbarIndex(index) ? HotbarCount : 0;
            int hi = IsHotbarIndex(index) ? SlotCount : HotbarCount;
            var src = slots[index];
            bool moved = false;

            // 같은 종류에 합친다 (회색 0 포함 — 같은 종류라 Room 이 100 이다)
            for (int i = lo; i < hi && slots[index].Count > 0; i++)
            {
                if (slots[i].Type != src.Type || slots[i].Room <= 0) continue;
                int put = Math.Min(slots[i].Room, slots[index].Count);
                slots[i].Count += put;
                slots[index].Count -= put;
                moved = true;
            }

            // 남으면 빈 칸으로
            if (slots[index].Count > 0)
            {
                for (int i = lo; i < hi; i++)
                {
                    if (!slots[i].IsEmpty) continue;
                    slots[i] = slots[index];
                    slots[index] = default;
                    moved = true;
                    break;
                }
            }

            if (!moved) return false;
            if (slots[index].Type != ItemType.None && slots[index].Count <= 0) slots[index] = default;
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 칸 하나를 통째로 정한다. 세이브 복원·치트·테스트 전용 — 게임 조작은 Add/Move 를 쓴다.
        /// count 0 은 핫바면 회색 0, 아니면 빈 칸이다.
        /// </summary>
        public void SetSlot(int index, ItemType type, int count)
        {
            if (index < 0 || index >= SlotCount) return;
            count = Math.Max(0, Math.Min(count, StackSize));
            if (type == ItemType.None || (count <= 0 && !IsHotbarIndex(index)))
                slots[index] = default;
            else
                slots[index] = new Slot { Type = type, Count = count };
            Changed?.Invoke();
        }

        public void Clear()
        {
            for (int i = 0; i < SlotCount; i++) slots[i] = default;
            Changed?.Invoke();
        }

        /// <summary>
        /// 세이브 복원 전용. 칸 순서를 그대로 되돌린다.
        /// Add() 로 되돌리면 칸 배치가 달라지므로(정렬·합쳐짐) 직접 넣는다.
        /// 핫바 칸은 개수 0 이어도 종류가 있으면 회색 0 으로 살린다. 나머지 칸은 0 이면 빈 칸.
        /// 배열이 짧으면 나머지 칸은 빈 칸이 되고, 길면 넘치는 부분은 버린다.
        /// </summary>
        public void Restore(int[] types, int[] counts)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                bool has = types != null && counts != null && i < types.Length && i < counts.Length;
                var type = has ? (ItemType)types[i] : ItemType.None;
                int count = has ? Math.Max(0, Math.Min(counts[i], StackSize)) : 0;

                if (type == ItemType.None || (count <= 0 && !IsHotbarIndex(i)))
                    slots[i] = default;
                else
                    slots[i] = new Slot { Type = type, Count = count };
            }
            Changed?.Invoke();
        }

        public override string ToString()
        {
            var parts = new System.Text.StringBuilder();
            for (int i = 0; i < SlotCount; i++)
            {
                if (i > 0) parts.Append(' ');
                if (i == HotbarCount && HotbarCount > 0) parts.Append("| ");
                parts.Append(slots[i].IsEmpty
                    ? "[     ]"
                    : $"[{ItemDatabase.ShortName(slots[i].Type)}{slots[i].Count,3}]");
            }
            return parts.ToString();
        }
    }
}
