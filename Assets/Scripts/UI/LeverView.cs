using System;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 2c 레버 UI. 상태 한 줄 + [출발] [타고 출발] [닫기]. 무엇을 할지는 인터랙터가 정한다(OnDepart) —
    /// 뷰는 레일망을 모른다. IModalView 라 UiGate 가 배타·커서·ESC 를 맡는다 (GameBootstrap 이 Register 한다).
    /// </summary>
    public class LeverView : MonoBehaviour, IModalView
    {
        const int TitleFont = 28;
        const int RowFont = 20;
        const float PanelWidth = 560f;
        const float PanelHeight = 250f;
        const float ButtonHeight = 42f;

        Canvas canvas;
        RectTransform panel;
        Text statusText;
        Button departButton, rideButton, closeButton;

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;

        public Button DepartButton { get { EnsureBuilt(); return departButton; } }
        public Button RideButton { get { EnsureBuilt(); return rideButton; } }
        public Button CloseButton { get { EnsureBuilt(); return closeButton; } }
        public string StatusText { get { EnsureBuilt(); return statusText.text; } }

        /// <summary>출발(ride=false) / 타고 출발(ride=true). 인터랙터가 물린다.</summary>
        public Action<bool> OnDepart;
        public Action OnClose;

        /// <summary>상태 문구·탑승 가능 여부를 다시 계산해 준다. 열릴 때와 Refresh 마다 부른다.</summary>
        public Func<string> Status;
        public Func<bool> CanRide;

        /// <summary>[타고 출발] 이 비활성인 이유(탈 수 있으면 null). 버튼 글자에 그대로 붙인다.</summary>
        public Func<string> RideReason;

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
            string reason = RideReason != null ? RideReason() : null;
            UiFactory.SetInteractable(rideButton, CanRide != null && CanRide());
            var rideLabel = rideButton.GetComponentInChildren<Text>();
            if (rideLabel != null)
                rideLabel.text = reason == null ? "타고 출발 (수레 3m 안)" : $"타고 출발 — {reason}";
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

            panel = UiFactory.CreatePanel("LeverPanel", transform);
            UiFactory.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(PanelWidth, PanelHeight));

            float y = -16f;
            var title = UiFactory.CreateText("Title", panel, TitleFont, TextAnchor.MiddleCenter);
            title.text = "레버";
            UiFactory.Place((RectTransform)title.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 36f));
            y -= 44f;

            statusText = UiFactory.CreateText("Status", panel, RowFont, TextAnchor.MiddleCenter, UiFactory.TextDim);
            statusText.text = "";
            UiFactory.Place((RectTransform)statusText.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 30f));
            y -= 44f;

            departButton = AddButton("DepartBtn", "출발 — 반대편 끝으로", ref y, () => OnDepart?.Invoke(false));
            rideButton = AddButton("RideBtn", "타고 출발 (수레 3m 안)", ref y, () => OnDepart?.Invoke(true));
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
