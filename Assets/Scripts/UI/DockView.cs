using System;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 2c 하역장·적재장 UI. 상태(방향·수레 유무·처리량·붙은 벨트/상자·옮긴 개수) + [닫기].
    /// 조작할 것이 없다 — 방향은 아이템이 정했고(하역장/적재장), 켜고 끄는 것도 없다. 상태를 읽는 창이다.
    /// IModalView 라 UiGate 가 배타·커서·ESC 를 맡는다.
    /// </summary>
    public class DockView : MonoBehaviour, IModalView
    {
        const int TitleFont = 28;
        const int RowFont = 20;
        const float PanelWidth = 640f;
        const float PanelHeight = 190f;
        const float ButtonHeight = 42f;

        Canvas canvas;
        RectTransform panel;
        Text titleText, statusText;
        Button closeButton;

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;
        public Button CloseButton { get { EnsureBuilt(); return closeButton; } }
        public string StatusText { get { EnsureBuilt(); return statusText.text; } }
        public string Title { get { EnsureBuilt(); return titleText.text; } }

        public Action OnClose;
        public Func<string> Status;
        string title = "하역장";

        public void Bind(string containerTitle, Func<string> status)
        {
            EnsureBuilt();
            title = string.IsNullOrEmpty(containerTitle) ? "하역장" : containerTitle;
            Status = status;
            Close();
        }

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
            titleText.text = title;
            statusText.text = Status != null ? Status() : "";
        }

        void Update()
        {
            if (IsOpen) Refresh();   // 옮긴 개수가 오르는 것이 보이게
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

            panel = UiFactory.CreatePanel("DockPanel", transform);
            UiFactory.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(PanelWidth, PanelHeight));

            float y = -16f;
            titleText = UiFactory.CreateText("Title", panel, TitleFont, TextAnchor.MiddleCenter);
            titleText.text = title;
            UiFactory.Place((RectTransform)titleText.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 36f));
            y -= 44f;

            statusText = UiFactory.CreateText("Status", panel, RowFont, TextAnchor.MiddleCenter, UiFactory.TextDim);
            statusText.text = "";
            UiFactory.Place((RectTransform)statusText.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 30f));
            y -= 50f;

            closeButton = UiFactory.CreateButton("CloseBtn", panel, "닫기 (E)", RowFont, () => OnClose?.Invoke());
            UiFactory.Place((RectTransform)closeButton.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 80f, ButtonHeight));

            panel.gameObject.SetActive(false);
        }
    }
}
