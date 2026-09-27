using System.Collections.Generic;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// TAB 인벤토리. **본 격자 9칸(인벤 칸 9~17)만** 그린다. 핫바 칸 0~8 은 그리지 않는다 —
    /// 화면 하단에 실제 핫바(HotbarView)가 늘 떠 있어서, 패널 안에 또 그리면 같은 것이 두 번 보인다.
    /// 드래그·더블클릭의 상대는 그 하단 핫바다: 패널이 열리는 동안 HotbarView 를 클릭·드롭을 받게 켜고
    /// (<see cref="HotbarView.SetInteractive"/>), 닫히면 도로 끈다. 게임 중에는 커서가 화면 중앙에 잠겨
    /// 하단 바에 닿을 수 없고, 커서를 풀면 굴착이 멈추므로 핫바가 클릭을 받아선 안 된다.
    ///
    /// **드래그 또는 더블클릭이다.** 칸을 끌어 다른 칸에 놓으면 옮겨지고(합치기·맞바꾸기·덮어쓰기는
    /// Inventory.MoveSlot 규칙), 더블클릭하면 핫바 ↔ 본 격자 사이를 오간다(Inventory.QuickMove).
    /// 회색 0 인 핫바 칸은 **한 번 클릭하면 빈 칸**이 된다(Inventory.ClearReserved) — 물건이 남은 칸은 그대로다.
    /// 드래그는 uGUI 의 IBeginDragHandler/IDragHandler/IDropHandler/IEndDragHandler 그대로이고,
    /// 테스트는 ExecuteEvents 로 같은 핸들러를 순서대로 부른다.
    ///
    /// **패널은 핫바 바로 위에 붙는다** (핫바 위 <see cref="GapAboveHotbar"/>). 화면 중앙에 두면 본 격자에서
    /// 핫바까지 300px 을 넘게 끌어야 한다. 칸 크기·간격을 핫바와 같게 맞춰 두 줄의 열이 세로로 나란하다.
    ///
    /// **정렬.** 패널과 차단판은 15. 열린 동안 핫바 캔버스는 16 (차단판 위 — 안 올리면 차단판이 드롭을 먹는다).
    /// 끌리는 라벨(DragGhost)은 17 — 핫바 위를 지날 때 핫바 뒤로 숨지 않게 자기 캔버스(overrideSorting)를 얹는다.
    /// 라벨은 raycastTarget 이 꺼져 있다 — 켜져 있으면 놓는 순간 레이캐스트가 라벨 자신에 맞아 대상 칸을 못 찾는다.
    ///
    /// **모달이다.** 열려 있는 동안 커서를 풀고 이동·굴착을 막는다(UiGate 가 한다).
    /// 그래서 화면 전체를 덮는 투명 판을 깔아 아래 UI 로 클릭이 새지 않게 한다.
    /// </summary>
    public class InventoryPanelView : MonoBehaviour, IModalView
    {
        /// <summary>상점·보관(10) 위, ESC 메뉴(20) 아래.</summary>
        public const int SortingOrder = 15;

        /// <summary>끌리는 라벨. 열린 동안 올라온 핫바(16)보다 위.</summary>
        public const int GhostSortingOrder = HotbarView.RaisedSortingOrder + 1;

        public const float PanelWidth = 980f;
        public const float PanelHeight = 192f;

        /// <summary>패널 아랫변과 하단 핫바 윗변 사이. 겹치지 않으면서 끌기 거리가 짧게.</summary>
        public const float GapAboveHotbar = 40f;

        /// <summary>패널 아랫변의 화면 아래로부터 높이 (핫바 아랫여백 + 핫바 칸 + 간격).</summary>
        public const float PanelBottom = HotbarView.BottomMargin + HotbarView.CellSize + GapAboveHotbar;

        const int TitleFont = 24;
        const int RowFont = 19;

        /// <summary>핫바와 같은 칸 크기·간격. 열이 나란해야 "이 칸을 저 칸으로" 가 눈에 보인다.</summary>
        public const float CellSize = HotbarView.CellSize;
        public const float CellGap = HotbarView.CellGap;

        static readonly Color SlotTint = new Color(0.22f, 0.24f, 0.28f, 0.95f);
        public static readonly Color DragSourceTint = new Color(0.55f, 0.50f, 0.25f, 0.95f);
        static readonly Color EmptyText = new Color(0.45f, 0.45f, 0.48f);

        Hotbar hotbar;
        Inventory inventory;
        PickaxeRack rack;
        HotbarView hotbarView;

        Canvas canvas;
        RectTransform panel;
        RectTransform blocker;
        Text headerText;
        Text hintText;

        readonly List<InventorySlotCell> cells = new List<InventorySlotCell>();

        RectTransform ghostRect;
        Image ghostImage;
        Text ghostText;

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;

        /// <summary>끌고 있는 출발 칸. 없으면 -1.</summary>
        public int DragSource { get; private set; } = -1;
        public bool DragGhostVisible => ghostRect != null && ghostRect.gameObject.activeSelf;

        /// <summary>실제로 쓴 세로 길이. PanelHeight 를 넘으면 아래가 잘린다 — 테스트가 잰다.</summary>
        public float ContentHeight { get; private set; }

        /// <summary>
        /// bottomHotbar 가 있으면 열리는 동안 그 핫바를 드롭 대상으로 켠다. 없으면(테스트·캡처의 일부) 패널만 돈다.
        /// </summary>
        public void Bind(Hotbar target, Inventory playerInventory, PickaxeRack pickaxes, HotbarView bottomHotbar = null)
        {
            Unsubscribe();

            hotbar = target;
            inventory = playerInventory;
            rack = pickaxes;
            hotbarView = bottomHotbar;

            EnsureBuilt();
            Subscribe();
            Refresh();
            Close();
        }

        bool subscribed;

        void Subscribe()
        {
            if (subscribed) return;
            if (hotbar != null) hotbar.Changed += Refresh;
            if (inventory != null) inventory.Changed += Refresh;
            if (rack != null) rack.Changed += Refresh;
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

        public void Open()
        {
            EnsureBuilt();
            IsOpen = true;
            panel.gameObject.SetActive(true);
            if (blocker != null) blocker.gameObject.SetActive(true);
            if (hotbarView != null) hotbarView.SetInteractive(this);   // 하단 핫바가 드롭·클릭을 받기 시작한다
            Refresh();
        }

        public void Close()
        {
            EnsureBuilt();
            IsOpen = false;
            CancelDrag();   // 끌던 중에 TAB/ESC 로 닫히면 라벨이 남는다
            panel.gameObject.SetActive(false);
            if (blocker != null) blocker.gameObject.SetActive(false);
            if (hotbarView != null) hotbarView.SetInteractive(null);   // 게임으로 돌아가면 핫바는 다시 투명하다
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        /// <summary>배치모드 스크린샷용.</summary>
        public void UseCameraSpace(Camera target)
        {
            EnsureBuilt();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = target;
            canvas.planeDistance = 1f;
        }

        void EnsureBuilt()
        {
            if (canvas != null) return;

            canvas = UiFactory.CreateCanvas(gameObject, SortingOrder);

            // 화면 전체를 덮는 투명 판. 이 패널보다 아래(sortingOrder < 15)에 있는 UI 로
            // 클릭이 새지 않게 막는다. 알파 0 이라도 레이캐스트는 받는다 —
            // 다만 완전 투명 메시가 컬링되면 판정에서 빠지므로 cullTransparentMesh 를 꺼 둔다.
            // 하단 핫바는 열린 동안 이 판 위(16)로 올라오므로 판이 그쪽 드롭을 먹지 않는다.
            blocker = UiFactory.CreateRect("ClickBlocker", transform);
            blocker.anchorMin = Vector2.zero;
            blocker.anchorMax = Vector2.one;
            blocker.offsetMin = Vector2.zero;
            blocker.offsetMax = Vector2.zero;
            var blockerImage = blocker.gameObject.AddComponent<Image>();
            blockerImage.color = new Color(0f, 0f, 0f, 0.35f);
            blockerImage.raycastTarget = true;
            blockerImage.canvasRenderer.cullTransparentMesh = false;

            // 화면 아래쪽, 핫바 바로 위. 가운데 정렬이라 핫바와 열이 맞는다.
            panel = UiFactory.CreatePanel("InventoryPanel", transform);
            UiFactory.Place(panel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                            new Vector2(0f, PanelBottom), new Vector2(PanelWidth, PanelHeight));

            float y = -14f;
            headerText = AddLine("Header", TitleFont, ref y, 32f);
            hintText = AddLine("Hint", RowFont, ref y, 26f);
            hintText.color = UiFactory.TextDim;
            hintText.text = "끌어서 아래 핫바에 놓는다. 더블클릭하면 핫바 ↔ 인벤 사이를 오간다. 회색 0 칸은 클릭하면 비운다.";
            y -= 6f;

            int hotbarCount = Inventory.HotbarSlotCount;
            int total = inventory != null ? inventory.SlotCount : Inventory.PlayerSlotCount;
            int mainCount = Mathf.Max(0, total - hotbarCount);
            float gridWidth = 9 * CellSize + 8 * CellGap;
            float left = (PanelWidth - gridWidth) * 0.5f;

            // ── 본 격자 (칸 9~). 핫바 칸 0~8 은 화면 하단 HotbarView 가 그린다 ──
            for (int i = 0; i < mainCount; i++)
            {
                int index = hotbarCount + i;
                int col = i % 9, row = i / 9;
                AddCell(index, $"Cell{index}", left + col * (CellSize + CellGap), y - row * (CellSize + CellGap));
            }
            int mainRows = (mainCount + 8) / 9;
            y -= mainRows * (CellSize + CellGap);

            ContentHeight = -y + 14f;

            // ── 드래그 라벨 (레이캐스트 안 받음). 올라온 핫바(16)보다 위(17)에 그리려고 자기 캔버스를 얹는다 ──
            ghostRect = UiFactory.CreateRect("DragGhost", transform);
            UiFactory.Place(ghostRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(CellSize, CellSize));
            var ghostCanvas = ghostRect.gameObject.AddComponent<Canvas>();
            ghostCanvas.overrideSorting = true;
            ghostCanvas.sortingOrder = GhostSortingOrder;
            ghostImage = ghostRect.gameObject.AddComponent<Image>();
            ghostImage.color = new Color(0.9f, 0.85f, 0.4f, 0.75f);
            ghostImage.raycastTarget = false;
            ghostText = UiFactory.CreateText("Label", ghostRect, RowFont, TextAnchor.MiddleCenter);
            var gt = (RectTransform)ghostText.transform;
            gt.anchorMin = Vector2.zero; gt.anchorMax = Vector2.one;
            gt.offsetMin = Vector2.zero; gt.offsetMax = Vector2.zero;
            ghostText.raycastTarget = false;
            ghostRect.SetAsLastSibling();
            ghostRect.gameObject.SetActive(false);

            panel.gameObject.SetActive(false);
            blocker.gameObject.SetActive(false);
        }

        void AddCell(int index, string name, float x, float y)
        {
            var rect = UiFactory.CreateRect(name, panel);
            UiFactory.Place(rect, new Vector2(0f, 1f), new Vector2(0f, 1f),
                            new Vector2(x, y), new Vector2(CellSize, CellSize));

            var image = rect.gameObject.AddComponent<Image>();
            image.color = SlotTint;
            image.raycastTarget = true;   // 드래그·드롭·클릭을 받는 면

            var label = UiFactory.CreateText("Label", rect, RowFont - 2, TextAnchor.MiddleCenter);
            var lt = (RectTransform)label.transform;
            lt.anchorMin = Vector2.zero; lt.anchorMax = Vector2.one;
            lt.offsetMin = new Vector2(2f, 2f); lt.offsetMax = new Vector2(-2f, -2f);
            label.raycastTarget = false;

            var cell = rect.gameObject.AddComponent<InventorySlotCell>();
            cell.Setup(this, index, image, label);
            cells.Add(cell);
        }

        Text AddLine(string name, int fontSize, ref float y, float height)
        {
            var text = UiFactory.CreateText(name, panel, fontSize, TextAnchor.MiddleLeft);
            UiFactory.Place((RectTransform)text.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                            new Vector2(20f, y), new Vector2(PanelWidth - 40f, height));
            y -= height;
            return text;
        }

        // ── 드래그 / 클릭 / 더블클릭 (패널 칸과 하단 핫바 칸이 부른다) ─────────────

        /// <summary>
        /// 끌기 시작. 빈 칸에서는 시작하지 않는다 (회색 0 칸은 끌어내서 비울 수 있다).
        /// 닫혀 있으면 어느 입구든 거부한다 — 패널 칸은 비활성이라 애초에 이벤트가 안 오지만, 하단 핫바 칸은
        /// 늘 활성이라 주인이 빠지는 것과 이 검사가 이중 안전장치다.
        /// </summary>
        public bool BeginDrag(int index, PointerEventData eventData)
        {
            if (!IsOpen || inventory == null || index < 0 || index >= inventory.SlotCount) return false;
            var slot = inventory.GetSlot(index);
            if (slot.IsEmpty) return false;

            DragSource = index;
            ghostText.text = slot.HasItem
                ? $"{ItemDatabase.ShortName(slot.Type)}\n{slot.Count:N0}"
                : $"{ItemDatabase.ShortName(slot.Type)}\n0";
            ghostRect.gameObject.SetActive(true);
            MoveGhost(eventData);
            if (hotbarView != null) hotbarView.SetDragSource(index);
            Refresh();
            return true;
        }

        public void Drag(PointerEventData eventData)
        {
            if (DragSource < 0) return;
            MoveGhost(eventData);
        }

        /// <summary>대상 칸에 놓았다. 출발 칸은 eventData.pointerDrag 가 아니라 여기서 기억한 것을 쓴다.</summary>
        public bool Drop(int targetIndex)
        {
            if (!IsOpen || DragSource < 0 || inventory == null) return false;
            bool moved = inventory.MoveSlot(DragSource, targetIndex);
            return moved;
        }

        /// <summary>끌기 끝 (놓았든 취소했든). 라벨을 치운다.</summary>
        public void EndDrag()
        {
            CancelDrag();
            Refresh();
        }

        void CancelDrag()
        {
            DragSource = -1;
            if (ghostRect != null) ghostRect.gameObject.SetActive(false);
            if (hotbarView != null) hotbarView.SetDragSource(-1);
        }

        /// <summary>한 번 클릭. 회색 0 칸이면 빈 칸이 된다. 물건이 있는 칸·빈 칸은 아무 일도 없다.</summary>
        public bool Click(int index)
        {
            if (!IsOpen || inventory == null) return false;
            return inventory.ClearReserved(index);
        }

        public bool DoubleClick(int index)
        {
            if (!IsOpen || inventory == null) return false;
            return inventory.QuickMove(index);
        }

        /// <summary>
        /// 라벨을 커서 자리로. 화면 좌표를 캔버스 로컬 좌표로 바꿔야 CanvasScaler(1920x1080 기준)
        /// 아래서도 커서와 어긋나지 않는다.
        /// </summary>
        void MoveGhost(PointerEventData eventData)
        {
            if (eventData == null || ghostRect == null) return;
            var canvasRect = (RectTransform)canvas.transform;
            var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, eventData.position, cam, out var local))
                ghostRect.anchoredPosition = local;
        }

        public void Refresh()
        {
            if (canvas == null || inventory == null) return;

            int used = inventory.UsedSlots();
            headerText.text = $"인벤토리   {used}/{inventory.SlotCount}칸 사용";

            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                var slot = inventory.GetSlot(cell.Index);

                cell.Label.text = slot.IsEmpty ? "" : $"{ItemDatabase.ShortName(slot.Type)}\n{slot.Count:N0}";
                cell.Label.color = slot.IsEmpty ? EmptyText : slot.HasItem ? UiFactory.TextNormal : UiFactory.TextDim;

                Color tint = SlotTint;
                if (!slot.IsEmpty) tint = TintOf(slot.Type, tint);
                if (cell.Index == DragSource) tint = DragSourceTint;
                cell.Image.color = tint;
            }
        }

        /// <summary>컨베이어는 실제 벨트 색을 옅게 깔아 화면에 놓인 것과 이어 보이게 한다.</summary>
        static Color TintOf(ItemType type, Color fallback)
        {
            if (!ItemDatabase.TryGetPlaceable(type, out var placeable)) return fallback;
            if (placeable.Kind != PlaceableKind.Conveyor) return fallback;

            Color belt = ConveyorRenderer.ColorOf((ConveyorKind)placeable.Variant);
            return new Color(belt.r, belt.g, belt.b, 0.9f);
        }

        // --- 테스트/진단용 ---

        /// <summary>패널이 그리는 칸 수. 본 격자만이라 9 다.</summary>
        public int CellCount { get { EnsureBuilt(); return cells.Count; } }

        /// <summary>패널 사각형. 하단 핫바와 겹치지 않는지 테스트가 잰다.</summary>
        public RectTransform PanelRect { get { EnsureBuilt(); return panel; } }

        /// <summary>index 번 인벤 칸의 GameObject. 본 격자(9~)만 있다 — 핫바 칸은 HotbarView.CellObject.</summary>
        public GameObject CellObject(int index)
        {
            EnsureBuilt();
            foreach (var c in cells)
                if (c.Index == index) return c.gameObject;
            return null;
        }

        public string CellText(int index)
        {
            EnsureBuilt();
            foreach (var c in cells)
                if (c.Index == index) return c.Label.text;
            return null;
        }

        public Color CellColor(int index)
        {
            EnsureBuilt();
            foreach (var c in cells)
                if (c.Index == index) return c.Image.color;
            return Color.clear;
        }

        public string GhostText => ghostText != null ? ghostText.text : null;
    }

    /// <summary>
    /// 인벤 칸 하나. uGUI 이벤트를 받아 패널에 넘기기만 한다 — 판정은 Inventory 가 한다.
    /// 패널의 본 격자 칸과 하단 핫바(HotbarView)의 칸이 같은 컴포넌트를 쓴다. 핫바 칸은 인벤이 열린 동안만
    /// 주인(패널)이 있고, 닫히면 주인이 없어 아무것도 하지 않는다 (레이캐스트도 그때 꺼진다).
    /// </summary>
    public class InventorySlotCell : MonoBehaviour,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler, IPointerClickHandler
    {
        InventoryPanelView owner;

        public int Index { get; private set; }
        public Image Image { get; private set; }
        public Text Label { get; private set; }

        public void Setup(InventoryPanelView panel, int index, Image image, Text label)
        {
            owner = panel;
            Index = index;
            Image = image;
            Label = label;
        }

        /// <summary>이벤트를 넘길 패널. null 이면 죽은 칸이다.</summary>
        public void SetOwner(InventoryPanelView panel) => owner = panel;

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (owner == null || !owner.BeginDrag(Index, eventData))
                eventData.pointerDrag = null;   // 빈 칸·주인 없음: 드래그가 아니다. Drop 이 출발 칸을 못 찾게 한다
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (owner != null) owner.Drag(eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (owner != null) owner.Drop(Index);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (owner != null) owner.EndDrag();
        }

        /// <summary>
        /// 한 번 클릭은 회색 0 비우기, 두 번은 빠른 이동. 세 번째 클릭은 새 더블클릭이 아니다 (clickCount == 2).
        /// **끌던 중이면 클릭이 아니다.** 입력 모듈(InputSystemUIInputModule·Standalone 둘 다)은 같은 칸 위에서
        /// 끌기를 놓으면 Drop 대신 Click 을 쏘고 그 뒤에 EndDrag 를 쏜다 — 그때 eventData.dragging 이 true 다.
        /// 회색 0 칸을 집었다가 제자리에 놓은 것(옮기려다 그만둠)이 "한 번 클릭" 으로 읽혀 비워지던 것을 여기서 거른다.
        /// 다른 칸 위에서 놓으면 애초에 클릭이 안 온다.
        /// </summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (owner == null || eventData.dragging) return;
            if (eventData.clickCount == 2) owner.DoubleClick(Index);
            else if (eventData.clickCount == 1) owner.Click(Index);
        }
    }
}
