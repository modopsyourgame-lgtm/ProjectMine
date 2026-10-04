using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 화면 하단 핫바 — 인벤 칸 0~8 을 그린다.
    ///
    /// 아이콘 에셋이 없으므로 **글자와 색이 아이콘 노릇을 한다.**
    /// 컨베이어 여섯 종류는 흐름 모양을 글자로 그리고(↑직진 / ↰좌측 / …) 칸 배경색도
    /// 실제 벨트 색(ConveyorRenderer.ColorOf)과 맞춰서, 화면에 깔린 벨트와 핫바가 같은 색으로 이어진다.
    ///
    /// 개수는 **그 칸의 개수**다. 예전엔 참조라 인벤 전체 합계를 보여줬는데, 이제 칸에 실제 아이템이
    /// 들어 있으므로 같은 종류가 두 칸에 있을 수 있다. 다 써서 0 이 된 칸은 회색 0 으로 남는다.
    ///
    /// **게임 중에는 클릭을 받지 않는다**(raycastTarget=false). 선택은 숫자키와 휠로 한다. 커서가 화면 중앙에
    /// 잠겨 있어 하단 바에 닿을 수도 없고, 커서를 풀면 굴착이 멈춘다. 화면 하단을 덮는 판이 클릭을 먹으면
    /// 그 아래 어떤 UI 도 못 누르게 된다.
    ///
    /// **TAB 인벤이 열린 동안만** 칸이 클릭·드래그·드롭을 받는다(<see cref="SetInteractive"/>). 인벤 패널은
    /// 핫바 줄을 따로 그리지 않으므로, 패널의 본 격자 ↔ 이 핫바 사이를 끌어다 놓는 것이 배치 조작이다.
    /// 그동안 캔버스를 패널의 차단판(15) 위(16)로 올린다 — 안 올리면 차단판이 드롭을 먹는다.
    /// 이벤트는 칸에 붙은 InventorySlotCell 이 받아 패널에 넘긴다. 판정은 Inventory 가 한다.
    /// </summary>
    public class HotbarView : MonoBehaviour
    {
        /// <summary>HUD(0) 위, 상점·보관(10) 아래. 닫힌 인벤 패널·상점이 열리면 그 아래에 깔린다.</summary>
        public const int SortingOrder = 5;

        /// <summary>인벤이 열린 동안. 패널·차단판(15) 위, ESC 메뉴(20) 아래.</summary>
        public const int RaisedSortingOrder = InventoryPanelView.SortingOrder + 1;

        public const float CellSize = 88f;
        public const float CellGap = 6f;
        public const float BottomMargin = 20f;

        static readonly Color CellBackground = new Color(0f, 0f, 0f, 0.62f);
        static readonly Color CellBorder = new Color(1f, 1f, 1f, 0.35f);
        static readonly Color SelectedBorder = new Color(1f, 0.92f, 0.45f, 1f);
        static readonly Color EmptyText = new Color(0.45f, 0.45f, 0.48f);

        Hotbar hotbar;
        Inventory inventory;
        PickaxeRack rack;

        Canvas canvas;
        RectTransform row;
        Image[] borders;
        Image[] fills;
        Text[] names;
        Text[] counts;
        Text[] keys;
        InventorySlotCell[] cells;

        /// <summary>인벤 패널이 끌고 있는 출발 칸. 핫바 칸이면 그 칸을 다르게 칠한다. 없으면 -1.</summary>
        int dragSource = -1;

        public Canvas Canvas => canvas;

        /// <summary>지금 칸이 클릭·드롭을 받는가 (= 인벤이 열려 있는가).</summary>
        public bool Interactive { get; private set; }

        public void Bind(Hotbar target, Inventory playerInventory, PickaxeRack pickaxes)
        {
            Unsubscribe();

            hotbar = target;
            inventory = playerInventory;
            rack = pickaxes;

            EnsureBuilt();
            Subscribe();
            Refresh();
        }

        bool subscribed;

        void Subscribe()
        {
            if (subscribed) return;
            if (hotbar != null) hotbar.Changed += Refresh;
            if (inventory != null) inventory.Changed += Refresh;
            if (rack != null) rack.Changed += Refresh;   // "장착" 표시가 한 박자 늦지 않게
            subscribed = true;
        }

        void Unsubscribe()
        {
            if (!subscribed) return;
            if (hotbar != null) hotbar.Changed -= Refresh;
            if (inventory != null) inventory.Changed -= Refresh;
            if (rack != null) rack.Changed -= Refresh;
            subscribed = false;
        }

        void OnDestroy() => Unsubscribe();

        /// <summary>배치모드 스크린샷용. Overlay 캔버스는 RenderTexture 캡처에 안 나온다.</summary>
        public void UseCameraSpace(Camera target)
        {
            EnsureBuilt();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = target;
            canvas.planeDistance = 1f;
        }

        /// <summary>
        /// 인벤 패널이 열릴 때 패널을 넘겨 부르고(칸이 클릭·드래그·드롭을 받는다, 캔버스가 차단판 위로),
        /// 닫힐 때 null 로 부른다(도로 투명해지고 원래 정렬로). 몇 번을 불러도 결과가 같다.
        /// </summary>
        public void SetInteractive(InventoryPanelView panel)
        {
            EnsureBuilt();
            bool on = panel != null;

            for (int i = 0; i < Hotbar.SlotCount; i++)
            {
                cells[i].SetOwner(panel);
                borders[i].raycastTarget = on;   // 칸 전체를 덮는 바깥 Image 가 레이캐스트를 받는다. 안쪽·글자는 계속 안 받는다
            }

            canvas.sortingOrder = on ? RaisedSortingOrder : SortingOrder;
            Interactive = on;
            if (!on) dragSource = -1;
            Refresh();
        }

        /// <summary>패널이 끌기 시작·끝에 부른다. 핫바 칸에서 끌기 시작했으면 그 칸이 출발 칸 색이 된다.</summary>
        public void SetDragSource(int index)
        {
            dragSource = index;
            Refresh();
        }

        void EnsureBuilt()
        {
            if (canvas != null) return;

            canvas = UiFactory.CreateCanvas(gameObject, SortingOrder);

            float totalWidth = Hotbar.SlotCount * CellSize + (Hotbar.SlotCount - 1) * CellGap;

            row = UiFactory.CreateRect("Row", transform);
            UiFactory.Place(row, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                            new Vector2(0f, BottomMargin), new Vector2(totalWidth, CellSize));

            borders = new Image[Hotbar.SlotCount];
            fills = new Image[Hotbar.SlotCount];
            names = new Text[Hotbar.SlotCount];
            counts = new Text[Hotbar.SlotCount];
            keys = new Text[Hotbar.SlotCount];
            cells = new InventorySlotCell[Hotbar.SlotCount];

            for (int i = 0; i < Hotbar.SlotCount; i++)
            {
                var cell = UiFactory.CreateRect($"Slot{i + 1}", row);
                UiFactory.Place(cell, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                                new Vector2(i * (CellSize + CellGap), 0f),
                                new Vector2(CellSize, CellSize));

                var border = cell.gameObject.AddComponent<Image>();
                border.color = CellBorder;
                border.raycastTarget = false;   // 인벤이 열리면 SetInteractive 가 켠다
                borders[i] = border;

                var inner = UiFactory.CreateRect("Inner", cell);
                inner.anchorMin = Vector2.zero;
                inner.anchorMax = Vector2.one;
                inner.offsetMin = new Vector2(3f, 3f);
                inner.offsetMax = new Vector2(-3f, -3f);
                var fill = inner.gameObject.AddComponent<Image>();
                fill.color = CellBackground;
                fill.raycastTarget = false;
                fills[i] = fill;

                keys[i] = Label($"Key{i + 1}", cell, 16, TextAnchor.UpperLeft, new Vector2(6f, -4f));
                keys[i].text = (i + 1).ToString();
                keys[i].color = new Color(1f, 1f, 1f, 0.55f);

                names[i] = Label($"Name{i + 1}", cell, 19, TextAnchor.MiddleCenter, new Vector2(0f, 6f));
                counts[i] = Label($"Count{i + 1}", cell, 17, TextAnchor.LowerCenter, new Vector2(0f, 5f));

                // 인벤 패널의 본 격자 칸과 같은 컴포넌트. 주인(패널)은 인벤이 열릴 때 들어오고 닫히면 빠진다.
                cells[i] = cell.gameObject.AddComponent<InventorySlotCell>();
                cells[i].Setup(null, i, fill, counts[i]);
            }
        }

        Text Label(string name, RectTransform parent, int size, TextAnchor anchor, Vector2 inset)
        {
            var text = UiFactory.CreateText(name, parent, size, anchor);
            var rect = (RectTransform)text.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(2f, 2f);
            rect.offsetMax = new Vector2(-2f, -2f);
            rect.anchoredPosition += inset;
            return text;
        }

        public void Refresh()
        {
            if (names == null || hotbar == null) return;

            for (int i = 0; i < Hotbar.SlotCount; i++)
            {
                var slot = hotbar[i];
                bool isSelected = i == hotbar.SelectedIndex;

                borders[i].color = isSelected ? SelectedBorder : CellBorder;
                fills[i].color = i == dragSource
                    ? InventoryPanelView.DragSourceTint
                    : BackgroundOf(slot.Type, isSelected);

                names[i].text = ItemDatabase.ShortName(slot.Type);
                counts[i].text = CountTextOf(slot);
                bool owned = slot.HasItem;
                names[i].color = slot.IsEmpty ? EmptyText
                                              : owned ? UiFactory.TextNormal : UiFactory.TextDim;
                counts[i].color = owned ? UiFactory.TextNormal : UiFactory.TextDim;
            }
        }

        /// <summary>컨베이어는 실제 벨트 색을 옅게 깔아 화면에 놓인 것과 이어 보이게 한다.</summary>
        public static Color BackgroundOf(ItemType type, bool isSelected)
        {
            Color background = CellBackground;

            if (ItemDatabase.TryGetPlaceable(type, out var placeable) && placeable.Kind == PlaceableKind.Conveyor)
            {
                Color belt = ConveyorRenderer.ColorOf((ConveyorKind)placeable.Variant);
                background = new Color(belt.r, belt.g, belt.b, 0.72f);
            }

            if (!isSelected) return background;
            return new Color(Mathf.Min(1f, background.r + 0.18f),
                             Mathf.Min(1f, background.g + 0.18f),
                             Mathf.Min(1f, background.b + 0.18f),
                             Mathf.Min(1f, background.a + 0.12f));
        }

        /// <summary>
        /// 아랫줄. 그 칸의 개수다. 빈 칸은 아무것도 안 쓰고, 회색 0 은 흐린 "0" 이다.
        /// 곡괭이 칸은 장착 중이면 "장착".
        /// </summary>
        string CountTextOf(Inventory.Slot slot)
        {
            if (slot.IsEmpty) return "";
            if (ItemDatabase.TryGetPickaxe(slot.Type, out var tier) && slot.HasItem)
                return rack != null && rack.Equipped == tier ? "장착" : "보유";
            if (ItemDatabase.IsFlattener(slot.Type) && slot.HasItem) return "보유";   // 소모하지 않는 도구 — 개수(1)를 보일 이유가 없다
            return slot.Count.ToString("N0");
        }

        // --- 테스트/진단용 ---
        public string NameText(int index) => names != null ? names[index].text : null;
        public string CountText(int index) => counts != null ? counts[index].text : null;
        public Color NameColor(int index) => names != null ? names[index].color : Color.clear;
        public Color CountColor(int index) => counts != null ? counts[index].color : Color.clear;
        public bool IsHighlighted(int index) =>
            borders != null && borders[index].color == SelectedBorder;
        public Color CellColor(int index) => fills != null ? fills[index].color : Color.clear;

        /// <summary>index 번 핫바 칸의 GameObject. ExecuteEvents 로 드래그·드롭·클릭을 보낼 대상.</summary>
        public GameObject CellObject(int index)
        {
            EnsureBuilt();
            return index >= 0 && index < Hotbar.SlotCount ? cells[index].gameObject : null;
        }

        /// <summary>그 칸이 지금 레이캐스트를 받는가. 인벤이 닫혀 있으면 false 여야 한다.</summary>
        public bool AcceptsRaycast(int index) => borders != null && borders[index].raycastTarget;

        /// <summary>핫바 줄 사각형. 인벤 패널과 겹치지 않는지 테스트가 잰다.</summary>
        public RectTransform RowRect { get { EnsureBuilt(); return row; } }
    }
}
