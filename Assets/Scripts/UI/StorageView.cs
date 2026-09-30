using System.Collections.Generic;
using ProjectMine.Items;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 보관함 인벤 패널. 플레이어 인벤 ↔ 다른 인벤 사이에서 아이템을 옮긴다.
    ///
    /// 광산수레 / 상자 / 추출기가 이 한 클래스를 같이 쓴다. 다른 것은 제목과 인벤뿐이라
    /// 컨테이너 종류를 알 필요가 없다. Bind 로 받은 Inventory 만 보고 그린다.
    ///
    /// 한 종류가 한 행이다. 버튼은 기호가 아니라 글로 쓴다 — "1개 넣기" / "전부 넣기" /
    /// "1개 꺼내기" / "전부 꺼내기". 기호(&gt;1, &gt;&gt;)는 방향을 외워야 읽힌다.
    /// 여기는 버튼 행이다. 행은 광석 4종뿐 — 곡괭이·설치물은 플레이어 인벤에 같이 들어 있어도
    /// 상자·수레에 넣지 않는다 (상자·수레는 광석 저장소다, SPEC 4-1·11장).
    ///
    /// 칸 수를 절대 가정하지 않는다. 추출기 인벤은 1칸(한 종류 100개)이라
    /// 행 4개 중 3개가 비어 있는 상태로 그려지는 것이 정상이다.
    /// </summary>
    public class StorageView : MonoBehaviour, IModalView
    {
        /// <summary>제목을 안 주면 광산수레로 본다. 수레 쪽 호출부가 예전 뜻 그대로 돌아가게.</summary>
        public const string DefaultTitle = "광산수레";

        // 버튼 문구. 테스트가 이 상수를 그대로 확인하므로 화면과 어긋날 수 없다.
        public const string PutOneLabel = "1개 넣기";
        public const string PutAllLabel = "전부 넣기";
        public const string TakeOneLabel = "1개 꺼내기";
        public const string TakeAllLabel = "전부 꺼내기";

        /// <summary>꺼내기 전용(추출기)일 때 쓰는 단 하나의 버튼. 개당 꺼내기는 없다.</summary>
        public const string TakeAllOnlyLabel = "전부 가져오기";

        const int TitleFont = 26;
        const int RowFont = 20;
        const float RowHeight = 34f;
        const float PanelWidth = 1060f;

        /// <summary>
        /// 패널 높이는 행 수를 따라간다. 위 16 + 헤더 36 + 간격 6 + 행들 + 아래 16.
        /// 추출기는 산출 광종 1행뿐이라 4행짜리 높이를 쓰면 빈 칸이 그대로 남는다.
        /// </summary>
        static float PanelHeightFor(int rowCount) => 74f + rowCount * RowHeight;

        /// <summary>버튼 폭. 가장 긴 문구 "전부 꺼내기"(20px 폰트 기준 약 106px)가 잘리지 않는 값이다.</summary>
        public const float ButtonWidth = 136f;

        /// <summary>꺼내기 전용 버튼은 문구가 한 글자 더 길다.</summary>
        public const float WideButtonWidth = 156f;

        /// <summary>
        /// 여러 종류를 담는 저장소(수레·상자·금고·컨테이너)의 기본 행 구성 = 광석 전부(<see cref="ItemDatabase.Ores"/>).
        /// 예전엔 광석을 손으로 적은 목록이라 광석이 늘 때마다(2e-1 다이아몬드·에메랄드) 사람이 따라 고쳐야 했다 —
        /// 하역장 목록이 그렇게 놓친 적이 있어(2e-2 에서 발견) 한 곳을 따라가게 했다.
        /// </summary>
        public static readonly ItemType[] AllItems = ItemDatabase.Ores;

        Inventory player;
        Inventory other;
        string title = DefaultTitle;

        /// <summary>그릴 행. 추출기는 산출 광종 하나뿐이다.</summary>
        ItemType[] items = AllItems;

        /// <summary>헤더 오른쪽에 덧붙일 한 줄. 매 Refresh 마다 다시 부른다 (추출기 잔여 시간).</summary>
        System.Func<string> status;

        Canvas canvas;
        RectTransform panel;
        Text headerText;
        readonly Dictionary<ItemType, Text> rowLabels = new Dictionary<ItemType, Text>();
        readonly Dictionary<ItemType, Button> putOne = new Dictionary<ItemType, Button>();
        readonly Dictionary<ItemType, Button> putAll = new Dictionary<ItemType, Button>();
        readonly Dictionary<ItemType, Button> takeOne = new Dictionary<ItemType, Button>();
        readonly Dictionary<ItemType, Button> takeAll = new Dictionary<ItemType, Button>();
        readonly List<GameObject> rowObjects = new List<GameObject>();

        bool rowsBuilt;
        bool rowsBuiltForPut;
        ItemType[] rowsBuiltForItems;

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;
        public string HeaderText { get { EnsureBuilt(); return headerText.text; } }

        /// <summary>지금 붙어 있는 컨테이너 이름. 헤더·행에 모두 이 이름이 들어간다.</summary>
        public string Title => title;

        // 테스트에서 실제 클릭을 보낼 수 있게 열어 둔다.
        // 넣기 버튼은 AllowPut 이 false 면 **존재하지 않는다**. 그때는 null 이다.
        public Button PutOneButton(ItemType t) => Find(putOne, t);
        public Button PutAllButton(ItemType t) => Find(putAll, t);
        public Button TakeOneButton(ItemType t) => Find(takeOne, t);
        public Button TakeAllButton(ItemType t) => Find(takeAll, t);
        public string RowText(ItemType t) { EnsureBuilt(); return rowLabels[t].text; }

        Button Find(Dictionary<ItemType, Button> table, ItemType t)
        {
            EnsureBuilt();
            return table.TryGetValue(t, out var button) ? button : null;
        }

        /// <summary>화면에 실제로 존재하는 버튼 수. 테스트가 "안 그려졌는지" 를 세는 데 쓴다.</summary>
        public int ButtonCount
        {
            get { EnsureBuilt(); return putOne.Count + putAll.Count + takeOne.Count + takeAll.Count; }
        }

        /// <summary>
        /// 넣기를 허용하는가. 추출기는 꺼내기 전용이다.
        ///
        /// 1칸짜리 추출기 인벤에 다른 광석을 하나라도 넣으면 그 칸이 막혀
        /// RoomFor(산출물) 이 0 이 되고 추출기가 영구히 멈춘다.
        /// "가득 차면 멈춘다" 와 다른 정지 사유라 플레이어가 원인을 알 수 없다.
        /// SPEC 11장도 추출기는 "내용물을 옮긴다" 고만 한다.
        ///
        /// **false 면 넣기 버튼을 만들지 않는다.** 회색으로 죽여 두면 "왜 안 눌리지" 가 되고,
        /// 안 눌리는 이유를 설명하는 안내 문구가 또 필요해진다. 아예 없으면 설명도 필요 없다.
        /// </summary>
        public bool AllowPut { get; private set; } = true;

        /// <summary>제목 없이 붙이면 광산수레다. 예전 2인자 호출부를 그대로 두기 위한 것.</summary>
        public void Bind(Inventory playerInventory, Inventory otherInventory)
        {
            Bind(playerInventory, otherInventory, DefaultTitle);
        }

        /// <param name="visibleItems">
        /// 그릴 행. null 이면 네 종류 전부. 추출기는 산출 광종 하나만 넘긴다 —
        /// 나머지 세 행은 영원히 0이고 버튼을 눌러도 아무 일이 없다.
        /// </param>
        /// <param name="statusText">
        /// 헤더에 덧붙일 한 줄. Refresh 마다 다시 부르므로 시간에 따라 변하는 값(잔여 시간)을 넣을 수 있다.
        /// </param>
        public void Bind(Inventory playerInventory, Inventory otherInventory, string containerTitle,
                         bool allowPut = true, ItemType[] visibleItems = null,
                         System.Func<string> statusText = null)
        {
            Unsubscribe();

            player = playerInventory;
            other = otherInventory;
            title = string.IsNullOrEmpty(containerTitle) ? DefaultTitle : containerTitle;
            AllowPut = allowPut;
            items = visibleItems != null && visibleItems.Length > 0 ? visibleItems : AllItems;
            status = statusText;

            EnsureBuilt();
            Subscribe();
            Close();
        }

        /// <summary>지금 그려져 있는 행의 광종. 테스트가 확인한다.</summary>
        public ItemType[] VisibleItems => items;

        // 추출기는 플레이어가 손대지 않아도 스스로 차오른다. 열어 둔 채 서 있으면
        // 화면이 Open 시점 숫자에 멈춰 있으므로, 내용이 바뀔 때마다 다시 그린다.
        // (수레·상자는 원래 필요 없었지만 같은 배선으로 두는 편이 안전하다)
        bool subscribed;

        void Subscribe()
        {
            if (subscribed) return;
            if (player != null) player.Changed += OnContentsChanged;
            if (other != null) other.Changed += OnContentsChanged;
            subscribed = true;
        }

        void Unsubscribe()
        {
            if (!subscribed) return;
            if (player != null) player.Changed -= OnContentsChanged;
            if (other != null) other.Changed -= OnContentsChanged;
            subscribed = false;
        }

        void OnContentsChanged()
        {
            if (IsOpen) Refresh();
        }

        void OnDestroy() => Unsubscribe();

        public void Open()
        {
            EnsureBuilt();
            IsOpen = true;
            panel.gameObject.SetActive(true);
            Refresh();
        }

        public void Close()
        {
            EnsureBuilt();
            IsOpen = false;
            panel.gameObject.SetActive(false);
        }

        /// <summary>배치모드 스크린샷용.</summary>
        public void UseCameraSpace(Camera target)
        {
            EnsureBuilt();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = target;
            canvas.planeDistance = 1f;
        }

        public void Refresh()
        {
            // UnityEngine.Object 라서 ?? / ?. 를 쓰면 안 된다 (== 오버로드를 건너뛴다).
            if (canvas == null || player == null || other == null) return;

            // 1칸짜리(추출기)는 "(0/1칸)" 이 아무것도 알려주지 않는다. 여러 칸일 때만 쓴다.
            string slots = other.SlotCount > 1 ? $" ({other.UsedSlots()}/{other.SlotCount}칸)" : "";
            string extra = status != null ? $"   {status()}" : "";

            headerText.text = $"{title}   {other.TotalCount():N0}/{other.Capacity:N0}개{slots}{extra}" +
                              $"      내 인벤 {player.TotalCount():N0}/{player.Capacity:N0}개";

            foreach (var item in items)
            {
                int mine = player.TotalCount(item);
                int there = other.TotalCount(item);
                rowLabels[item].text = $"{ItemDatabase.DisplayName(item),-4}   내 {mine,5:N0}      {title} {there,5:N0}";

                // 넣기 버튼은 AllowPut 이 false 면 애초에 없다. 있을 때만 상태를 갱신한다.
                if (AllowPut)
                {
                    bool canPut = mine > 0 && other.RoomFor(item) > 0;
                    UiFactory.SetInteractable(putOne[item], canPut);
                    UiFactory.SetInteractable(putAll[item], canPut);
                }

                bool canTake = there > 0 && player.RoomFor(item) > 0;
                if (takeOne.TryGetValue(item, out var one)) UiFactory.SetInteractable(one, canTake);
                UiFactory.SetInteractable(takeAll[item], canTake);
            }
        }

        void EnsureBuilt()
        {
            if (canvas == null)
            {
                // 상점(10)과 같은 층. ESC 메뉴(20)보다는 아래다.
                canvas = UiFactory.CreateCanvas(gameObject, sortingOrder: 10);

                panel = UiFactory.CreatePanel("StoragePanel", transform);
                UiFactory.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                Vector2.zero, new Vector2(PanelWidth, PanelHeightFor(items.Length)));

                float headerY = -16f;
                headerText = AddLine("Header", TitleFont, ref headerY, 36f);
                panel.gameObject.SetActive(false);
            }

            // 넣기 여부나 행 구성이 바뀌면 행을 통째로 다시 만든다.
            // 추출기 패널과 상자 패널이 같은 인스턴스를 돌려 쓰기 때문이다(GameBootstrap.MachineView).
            if (rowsBuilt && rowsBuiltForPut == AllowPut && SameItems(rowsBuiltForItems, items)) return;
            BuildRows();
        }

        static bool SameItems(ItemType[] a, ItemType[] b)
        {
            if (a == null || b == null) return false;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        void BuildRows()
        {
            foreach (var go in rowObjects)
                if (go != null) DestroyImmediate(go);
            rowObjects.Clear();
            rowLabels.Clear();
            putOne.Clear();
            putAll.Clear();
            takeOne.Clear();
            takeAll.Clear();

            // 오른쪽 끝에서부터 버튼을 쌓고, 남은 왼쪽을 행 글자에 준다.
            // 문구가 길어지면 폭을 여기서만 늘리면 된다 — 글자가 잘리는 일이 없게.
            float takeAllWidth = AllowPut ? ButtonWidth : WideButtonWidth;
            float takeAllX = -20f;
            float takeOneX = takeAllX - takeAllWidth - 8f;
            float putAllX = takeOneX - ButtonWidth - 16f;
            float putOneX = putAllX - ButtonWidth - 8f;
            float rightInset = AllowPut ? -(putOneX - ButtonWidth) + 8f : -(takeAllX - takeAllWidth) + 8f;

            // 행 수가 바뀌면 패널 높이도 바뀐다. 안 그러면 아래가 빈 채로 남는다.
            panel.sizeDelta = new Vector2(PanelWidth, PanelHeightFor(items.Length));

            float y = -58f;   // 헤더(16 + 36) 아래에서 6px 띄운 자리
            foreach (var item in items)
            {
                var label = AddLine($"Row_{item}", RowFont, ref y, RowHeight, rightInset);
                rowLabels[item] = label;
                rowObjects.Add(label.gameObject);

                var captured = item;

                if (AllowPut)
                {
                    putOne[item] = AddRowButton($"PutOne_{item}", PutOneLabel, putOneX, y, ButtonWidth,
                        () => { InventoryTransfer.Move(player, other, captured, 1); Refresh(); });
                    putAll[item] = AddRowButton($"PutAll_{item}", PutAllLabel, putAllX, y, ButtonWidth,
                        () => { InventoryTransfer.MoveAll(player, other, captured); Refresh(); });
                    takeOne[item] = AddRowButton($"TakeOne_{item}", TakeOneLabel, takeOneX, y, ButtonWidth,
                        () => { InventoryTransfer.Move(other, player, captured, 1); Refresh(); });
                }

                // 꺼내기 전용이면 "전부 가져오기" 하나만 둔다. 개당 꺼내기는 없앴다 —
                // 1칸짜리 추출기에서 한 개씩 빼는 조작은 쓸 일이 없다.
                takeAll[item] = AddRowButton($"TakeAll_{item}",
                    AllowPut ? TakeAllLabel : TakeAllOnlyLabel, takeAllX, y, takeAllWidth,
                    () => { InventoryTransfer.MoveAll(other, player, captured); Refresh(); });
            }

            rowsBuilt = true;
            rowsBuiltForPut = AllowPut;
            rowsBuiltForItems = items;
        }

        /// <summary>패널 크기. 행 수에 맞게 줄었는지 테스트가 잰다.</summary>
        public Vector2 PanelSize { get { EnsureBuilt(); return panel.sizeDelta; } }
        public int RowCount { get { EnsureBuilt(); return rowLabels.Count; } }

        Button AddRowButton(string name, string label, float x, float y, float width,
                            System.Action onClick)
        {
            var button = UiFactory.CreateButton(name, panel, label, RowFont, onClick);
            UiFactory.Place((RectTransform)button.transform, new Vector2(1f, 1f), new Vector2(1f, 1f),
                            new Vector2(x, y + RowHeight), new Vector2(width, RowHeight - 4f));
            rowObjects.Add(button.gameObject);
            return button;
        }

        Text AddLine(string name, int fontSize, ref float y, float height, float rightInset = 16f)
        {
            var text = UiFactory.CreateText(name, panel, fontSize, TextAnchor.MiddleLeft);
            UiFactory.Place((RectTransform)text.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                            new Vector2(16f, y), new Vector2(PanelWidth - 16f - rightInset, height));
            y -= height;
            return text;
        }
    }
}
