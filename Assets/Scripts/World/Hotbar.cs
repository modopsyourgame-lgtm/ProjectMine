using System;
using ProjectMine.Items;
using ProjectMine.Voxel;

namespace ProjectMine.World
{
    /// <summary>
    /// 화면 하단 빠른 선택 — **인벤 칸 0~8 중 지금 고른 칸**.
    ///
    /// 예전에는 Inventory / MachineStock / PickaxeRack 을 가리키는 참조 표였다. 이제 핫바는
    /// 인벤의 일부다(SPEC 13장): 칸에 실제 아이템이 들어 있고, 개수는 그 칸의 개수다.
    /// 이 클래스에 남은 상태는 **고른 칸 번호** 하나뿐이다. 내용은 전부 <see cref="Inventory"/> 가 쥔다.
    /// 고른 칸이 없는 상태(<see cref="None"/>, 맨손)가 있다 — 설치 모드에서 빠져나오는 유일한 길이다.
    /// 같은 숫자키를 한 번 더 누르거나 굴착을 시작하면 손을 비운다(<see cref="Toggle"/>, <see cref="DeselectPlaceable"/>).
    ///
    /// **왜 9칸인가.** 숫자키 1~9 와 1:1 로 맞는다. 10칸으로 하면 마지막 칸이 0 키가 되어
    /// "9 다음이 0" 이라는 규칙을 따로 외워야 한다.
    ///
    /// MonoBehaviour 가 아니다. 씬 없이 테스트에서 돌아간다.
    /// </summary>
    public class Hotbar
    {
        public const int SlotCount = Inventory.HotbarSlotCount;

        /// <summary>고른 칸이 없다(맨손). <see cref="SelectedIndex"/> 가 이 값이면 Q 는 아무것도 놓지 않고 고스트·안내도 없다.</summary>
        public const int None = -1;

        readonly Inventory inventory;
        int selected;

        /// <summary>선택이 바뀔 때마다. UI 가 이걸 듣고 다시 그린다.</summary>
        public event Action Changed;

        /// <summary>선택이 바뀔 때만. 곡괭이 장착이 여기서 따라간다.</summary>
        public event Action<int> SelectionChanged;

        public Hotbar(Inventory inventory)
        {
            this.inventory = inventory;
        }

        public Inventory Inventory => inventory;

        /// <summary>고른 칸 번호. 없으면 <see cref="None"/>(-1).</summary>
        public int SelectedIndex => selected;

        /// <summary>무엇이든 고른 칸이 있는가. false 면 맨손이다.</summary>
        public bool HasSelection => selected >= 0;

        /// <summary>고른 칸의 내용. 인벤이 없거나 맨손이면 빈 칸.</summary>
        public Inventory.Slot Current => inventory != null && selected >= 0 ? inventory.GetSlot(selected) : default;

        /// <summary>i 번 핫바 칸의 내용.</summary>
        public Inventory.Slot this[int index] =>
            inventory != null && index >= 0 && index < SlotCount ? inventory.GetSlot(index) : default;

        /// <summary>
        /// 지금 고른 칸에 든 설치물. 개수가 0(회색 0)이어도 종류가 설치물이면 true —
        /// 안내 문구가 "재고 없음" 을 내야 하기 때문이다. 개수는 Current.Count 로 본다.
        /// </summary>
        public bool TryGetPlaceable(out Placeable placeable) =>
            ItemDatabase.TryGetPlaceable(Current.Type, out placeable);

        /// <summary>지금 고른 칸에 든 곡괭이. 개수가 0 이면 false (팔아 버린 칸이다).</summary>
        public bool TryGetPickaxe(out PickaxeTier tier)
        {
            var slot = Current;
            if (slot.HasItem && ItemDatabase.TryGetPickaxe(slot.Type, out tier)) return true;
            tier = default;
            return false;
        }

        /// <summary>칸을 고른다. 범위 밖이면 무시한다. 이미 고른 칸이면 아무 일도 없다(해제하지 않는다 — 그건 <see cref="Toggle"/>).</summary>
        public bool Select(int index)
        {
            if (index < 0 || index >= SlotCount) return false;
            if (selected == index) return false;

            selected = index;
            SelectionChanged?.Invoke(selected);
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 숫자키. 다른 칸이면 고르고, **이미 고른 칸이면 해제**해 맨손이 된다 — 설치 모드에서 빠져나오는 길.
        /// 곡괭이 칸도 같은 규칙이지만 장착은 풀리지 않는다(SelectionChanged 를 받는 쪽이 곡괭이가 아닌 칸에선 장착을 안 건드린다).
        /// </summary>
        public bool Toggle(int index)
        {
            if (index < 0 || index >= SlotCount) return false;
            return selected == index ? Deselect() : Select(index);
        }

        /// <summary>손을 비운다. 이미 맨손이면 아무 일도 없다.</summary>
        public bool Deselect()
        {
            if (selected == None) return false;
            selected = None;
            SelectionChanged?.Invoke(selected);
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 굴착이 시작될 때 — 고른 칸이 **설치물**이면 손을 비운다. 곡괭이·광석·빈 칸은 그대로 둔다(설치 상태가 아니다).
        /// 굴착과 설치를 동시에 들고 있을 이유가 없고, 파는 동안 고스트가 시야에 남는 것이 성가시다.
        /// </summary>
        public bool DeselectPlaceable() => TryGetPlaceable(out _) && Deselect();

        /// <summary>마우스 휠. 끝에서 반대편으로 돈다. 맨손에서 아래로 굴리면 1번, 위로 굴리면 9번. 휠로는 해제되지 않는다.</summary>
        public bool Step(int delta)
        {
            if (delta == 0) return false;
            if (selected == None) return Select(delta > 0 ? 0 : SlotCount - 1);
            int next = ((selected + delta) % SlotCount + SlotCount) % SlotCount;
            return Select(next);
        }

        /// <summary>
        /// 세이브 복원. SelectionChanged 를 쏘지 않는다 —
        /// 선택이 곧 곡괭이 장착이므로, 복원이 그걸 쏘면 파일에 저장된 pickaxes.equipped 를
        /// 핫바가 덮어써서 "장착이 두 곳에서 정해지는" 상태가 된다.
        /// 설치물과 평탄화 도구는 선택 이벤트가 아니라 매 프레임 <see cref="TryGetPlaceable"/> 로 읽으므로 복원 뒤에도 그대로 켜져 있다 —
        /// 이벤트로 켜는 도구를 만들면 불러온 직후엔 안 켜진다는 점을 기억하라.
        /// </summary>
        public void Restore(int selectedIndex)
        {
            // 맨손(-1)도 저장 대상이다 — "무엇을 들고 있었나" 는 위치·시선처럼 이어져야 한다. 범위 밖 값만 1번으로.
            selected = selectedIndex == None || (selectedIndex >= 0 && selectedIndex < SlotCount) ? selectedIndex : 0;
            Changed?.Invoke();
        }

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder(selected == None ? "핫바(맨손)" : "핫바");
            for (int i = 0; i < SlotCount; i++)
            {
                var slot = this[i];
                sb.Append(i == selected ? " [" : " ")
                  .Append(i + 1).Append('=')
                  .Append(slot.IsEmpty ? "-" : $"{ItemDatabase.ShortName(slot.Type)}{slot.Count}")
                  .Append(i == selected ? "]" : "");
            }
            return sb.ToString();
        }
    }
}
