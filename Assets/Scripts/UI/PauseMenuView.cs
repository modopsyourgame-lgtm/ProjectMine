using System;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// ESC 메뉴. 항목은 SPEC 10장이 요구하는 네 개뿐이다 — 저장 / 불러오기 / 계속하기 / 종료.
    /// 설정도 키 리바인딩도 타이틀 화면도 없다.
    ///
    /// 상점 패널과 같은 방식으로 만든다. 코드로 조립하고 꾸미지 않는다.
    /// </summary>
    public class PauseMenuView : MonoBehaviour, IModalView
    {
        const int TitleFont = 30;
        const int ButtonFont = 22;
        const int StatusFont = 18;
        const float PanelWidth = 420f;
        const float PanelHeight = 330f;
        const float ButtonHeight = 44f;

        Canvas canvas;
        RectTransform panel;
        Text statusText;

        Button saveButton;
        Button loadButton;
        Button resumeButton;
        Button quitButton;

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;

        // 테스트에서 실제 클릭을 보낼 수 있게 열어둔다.
        public Button SaveButton { get { EnsureBuilt(); return saveButton; } }
        public Button LoadButton { get { EnsureBuilt(); return loadButton; } }
        public Button ResumeButton { get { EnsureBuilt(); return resumeButton; } }
        public Button QuitButton { get { EnsureBuilt(); return quitButton; } }
        public string StatusText { get { EnsureBuilt(); return statusText.text; } }

        /// <summary>버튼이 눌렸을 때 무엇을 할지는 컨트롤러가 정한다.</summary>
        public Action OnSave, OnLoad, OnResume, OnQuit;

        public void Open()
        {
            EnsureBuilt();
            IsOpen = true;
            panel.gameObject.SetActive(true);
            RefreshLoadButton();
        }

        public void Close()
        {
            EnsureBuilt();
            IsOpen = false;
            panel.gameObject.SetActive(false);
        }

        /// <summary>저장/불러오기 결과를 메뉴 안에 그대로 보여준다. 닫지 않는다.</summary>
        public void ShowStatus(string message)
        {
            EnsureBuilt();
            statusText.text = message ?? "";
        }

        /// <summary>저장 파일이 없으면 불러오기를 누를 수 없게 한다.</summary>
        public void SetLoadAvailable(bool available)
        {
            EnsureBuilt();
            UiFactory.SetInteractable(loadButton, available);
        }

        /// <summary>배치모드 스크린샷용.</summary>
        public void UseCameraSpace(Camera target)
        {
            EnsureBuilt();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = target;
            canvas.planeDistance = 1f;
        }

        void RefreshLoadButton() => SetLoadAvailable(Save.SaveSystem.Exists());

        void EnsureBuilt()
        {
            if (canvas != null) return;

            // 상점(10) 보다 위에 뜬다. ESC 메뉴는 무엇이든 덮어야 한다.
            canvas = UiFactory.CreateCanvas(gameObject, sortingOrder: 20);

            panel = UiFactory.CreatePanel("PauseMenuPanel", transform);
            UiFactory.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(PanelWidth, PanelHeight));

            float y = -20f;

            var title = UiFactory.CreateText("Title", panel, TitleFont, TextAnchor.MiddleCenter);
            title.text = "일시정지";
            UiFactory.Place((RectTransform)title.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 38f));
            y -= 52f;

            saveButton = AddButton("SaveBtn", "저장", ref y, () => OnSave?.Invoke());
            loadButton = AddButton("LoadBtn", "불러오기", ref y, () => OnLoad?.Invoke());
            resumeButton = AddButton("ResumeBtn", "계속하기", ref y, () => OnResume?.Invoke());
            quitButton = AddButton("QuitBtn", "종료", ref y, () => OnQuit?.Invoke());

            y -= 10f;
            statusText = UiFactory.CreateText("Status", panel, StatusFont, TextAnchor.UpperCenter, UiFactory.TextDim);
            statusText.text = "";
            UiFactory.Place((RectTransform)statusText.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 40f, 44f));

            panel.gameObject.SetActive(false);
        }

        Button AddButton(string name, string label, ref float y, Action onClick)
        {
            var button = UiFactory.CreateButton(name, panel, label, ButtonFont, onClick);
            UiFactory.Place((RectTransform)button.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                            new Vector2(0f, y), new Vector2(PanelWidth - 80f, ButtonHeight));
            y -= ButtonHeight + 8f;
            return button;
        }
    }
}
