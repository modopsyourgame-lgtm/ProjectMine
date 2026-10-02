using System;
using ProjectMine.Items;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 2d-1 정밀 컨베이어 UI. 지정 광종을 고르는 창 — 상태 한 줄 + 광종 버튼(구리·철·금·사금) + 해제 + 닫기.
    /// 무엇을 할지는 인터랙터가 정한다(OnPick/OnClear) — 뷰는 컨베이어망을 모른다.
    /// IModalView 라 UiGate 가 배타·커서·ESC 를 맡는다.
    ///
    /// **2e-2 후속: 언로더의 지정 창도 이 클래스를 그대로 쓴다**(SPEC 19장 — "정밀 컨베이어의 지정 UI 를 재사용") —
    /// 종류를 하나 고르거나 해제하는 창이라 같은 모양이다. 다른 것은 제목·해제 버튼 문구·상태 줄 수뿐이라
    /// <see cref="Configure"/> 로 바꾼다(다른 GameObject 의 다른 인스턴스, GameBootstrap 이 만든다).
    /// </summary>
    public class PrecisionConveyorView : MonoBehaviour, IModalView
    {
        const int TitleFont = 28;
        const int RowFont = 20;
        const float PanelWidth = 560f;
        // 2d-2: 지정 가능한 항목이 광석 4종에서 광석 4 + 가공품 6 = 10종으로 늘었다(해제·닫기까지 버튼 12개).
        // 460 은 광종 4개 시절 값이다 — 버튼이 늘어난 만큼(6개 x 48px) 키운다.
        // 2e-1: 다이아몬드·에메랄드가 광석에 추가되어 10종 -> 12종. 2개 x 48px 더 키운다.
        const float BasePanelHeight = 856f;
        const float ButtonHeight = 42f;
        /// <summary>상태 줄 하나의 높이. 한 줄보다 길게 쓰는 창(언로더)은 줄 수만큼 패널이 커진다.</summary>
        const float StatusLineHeight = 26f;

        string titleLabel = "정밀 컨베이어";
        string clearLabel = "해제 — 전부 직진";
        int statusLines = 1;
        Text titleText;
        Text clearLabelText;

        float PanelHeight => BasePanelHeight + (statusLines - 1) * StatusLineHeight;

        /// <summary>
        /// 제목·해제 버튼 문구·상태 줄 수를 정한다. **처음 그려지기 전에** 불러야 줄 수가 반영된다(GameBootstrap 이 만들자마자
        /// 부른다). 이미 그려졌으면 글자만 바꾸고 줄 수는 그대로다.
        /// </summary>
        public void Configure(string title, string clear, int lines = 1)
        {
            titleLabel = title;
            clearLabel = clear;
            if (canvas == null) statusLines = Mathf.Max(1, lines);
            if (titleText != null) titleText.text = titleLabel;
            if (clearLabelText != null) clearLabelText.text = clearLabel;
        }

        // 2e-1: 광석 6종(구리·철·금·사금·다이아몬드·에메랄드) + 가공품 6종 — 벨트를 타는 것이면
        // 정밀 컨베이어가 지정할 수 있어야 한다.
        static readonly ItemType[] Ores = ItemDatabase.FilterableItems;

        Canvas canvas;
        RectTransform panel;
        Text statusText;
        Button[] oreButtons;
        Button clearButton, closeButton;

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;
        public string StatusText { get { EnsureBuilt(); return statusText.text; } }
        public Button OreButton(int index) { EnsureBuilt(); return oreButtons[index]; }
        public Button ClearButton { get { EnsureBuilt(); return clearButton; } }
        public Button CloseButton { get { EnsureBuilt(); return closeButton; } }

        /// <summary>광종 버튼을 누르면. 인터랙터가 ConveyorNetwork.SetFilter 로 물린다.</summary>
        public Action<ItemType> OnPick;
        public Action OnClear;
        public Action OnClose;
        public Func<string> Status;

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

        public void Refresh()
        {
            EnsureBuilt();
            statusText.text = Status != null ? Status() : "";
        }

        void Update()
        {
            if (IsOpen) Refresh();   // 다른 곳(세이브 복원 등)이 지정을 바꿔도 열린 채 반영되게
        }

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
            canvas = UiFactory.CreateCanvas(gameObject, sortingOrder: 10);

            panel = UiFactory.CreatePanel("PrecisionPanel", transform);
            UiFactory.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(PanelWidth, PanelHeight));

            float y = -16f;
            titleText = UiFactory.CreateText("Title", panel, TitleFont, TextAnchor.MiddleCenter);
            titleText.text = titleLabel;
            UiFactory.Place((RectTransform)titleText.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 36f));
            y -= 44f;

            float statusHeight = 30f + (statusLines - 1) * StatusLineHeight;
            statusText = UiFactory.CreateText("Status", panel, RowFont, TextAnchor.MiddleCenter, UiFactory.TextDim);
            statusText.text = "";
            UiFactory.Place((RectTransform)statusText.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, statusHeight));
            y -= statusHeight + 14f;

            oreButtons = new Button[Ores.Length];
            for (int i = 0; i < Ores.Length; i++)
            {
                var ore = Ores[i];   // 클로저가 붙잡을 지역 변수 — 루프 변수 i 를 직접 넘기지 않는다
                oreButtons[i] = AddButton($"OreBtn{i}", ItemDatabase.DisplayName(ore), ref y, () => OnPick?.Invoke(ore));
            }

            clearButton = AddButton("ClearBtn", clearLabel, ref y, () => OnClear?.Invoke());
            clearLabelText = clearButton.GetComponentInChildren<Text>();
            closeButton = AddButton("CloseBtn", "닫기 (E)", ref y, () => OnClose?.Invoke());

            panel.gameObject.SetActive(false);
        }

        Button AddButton(string name, string label, ref float y, Action onClick)
        {
            var button = UiFactory.CreateButton(name, panel, label, RowFont, onClick);
            UiFactory.Place((RectTransform)button.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 80f, ButtonHeight));
            y -= ButtonHeight + 6f;
            return button;
        }
    }
}
