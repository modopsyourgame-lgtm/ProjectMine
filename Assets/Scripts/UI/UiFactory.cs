using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// uGUI 조각을 코드로 찍어내는 헬퍼.
    ///
    /// 이 프로젝트는 씬에 GameBootstrap 하나만 두고 나머지를 전부 코드로 조립한다.
    /// UI Toolkit 은 PanelSettings/UXML/USS 에셋이 필요하지만 uGUI 는 에셋이 0개다.
    /// 스프라이트도 안 쓴다. 테두리는 "바깥 Image + 안쪽에 조금 작은 Image" 로 만든다.
    /// </summary>
    public static class UiFactory
    {
        public static readonly Color PanelBackground = new Color(0f, 0f, 0f, 0.78f);
        public static readonly Color PanelBorder = new Color(1f, 1f, 1f, 0.55f);
        public static readonly Color ButtonNormal = new Color(0.22f, 0.24f, 0.28f, 0.95f);
        public static readonly Color ButtonDisabled = new Color(0.14f, 0.14f, 0.16f, 0.85f);
        public static readonly Color TextNormal = Color.white;
        public static readonly Color TextDim = new Color(0.65f, 0.65f, 0.65f);

        static Font cachedFont;

        public static Font Font
        {
            get
            {
                if (cachedFont != null) return cachedFont;

                // Unity 6 의 내장 폰트. 예전 이름으로 들어오는 환경도 있어 둘 다 시도한다.
                // ?? 를 쓰면 안 된다 — UnityEngine.Object 는 == 를 오버로드해 "없음" 을 null 로 보이게 하는데
                // C# 의 ?? / ?. 는 그 오버로드를 건너뛴다. 항상 명시적으로 == null 로 비교해야 한다.
                cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (cachedFont == null) cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                if (cachedFont == null) Debug.LogWarning("[UI] 내장 폰트를 찾지 못했다. 글자가 안 보인다.");
                return cachedFont;
            }
        }

        /// <summary>
        /// uGUI 버튼은 씬에 EventSystem 이 없으면 화면에 보여도 클릭이 전혀 먹지 않는다.
        /// 에디터에서 UI 를 만들면 Unity 가 자동으로 넣어주지만, 코드로 Canvas 만 만들면 아무도 안 만들어 준다.
        ///
        /// 이 프로젝트는 New Input System 전용(activeInputHandler=1)이라
        /// 구식 StandaloneInputModule 이 아니라 InputSystemUIInputModule 을 써야 한다.
        /// </summary>
        public static EventSystem EnsureEventSystem()
        {
            if (EventSystem.current != null) return EventSystem.current;

            var existing = UnityEngine.Object.FindFirstObjectByType<EventSystem>();
            if (existing != null) return existing;

            var go = new GameObject("EventSystem");
            var system = go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
            return system;
        }

        /// <summary>
        /// 캔버스 기준 해상도. **패널은 이 좌표계 안에서 그려지므로, 16:9 화면에서는 세로 1080 을 넘는 패널이 위·아래로
        /// 잘려 나간다.** 패널 크기 상수를 바꿀 때 테스트가 이 값과 비교한다(2e-1 이 상점 패널을 1150 으로 키웠다가
        /// 1080 을 넘겼는데 그걸 잡는 테스트가 없었다 — 2e-2 에서 발견해 고치고 검사를 붙였다).
        /// </summary>
        public const float ReferenceWidth = 1920f;
        public const float ReferenceHeight = 1080f;

        public static Canvas CreateCanvas(GameObject host, int sortingOrder = 0)
        {
            EnsureEventSystem();

            // GetComponent 가 "없음" 을 돌려줘도 ?? 는 그걸 null 로 보지 않는다 (위 Font 주석 참고).
            var canvas = host.GetComponent<Canvas>();
            if (canvas == null) canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            var scaler = host.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = host.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            scaler.matchWidthOrHeight = 0.5f;

            if (host.GetComponent<GraphicRaycaster>() == null) host.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        public static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>테두리만 있는 패널. 스프라이트 없이 두 겹으로 만든다.</summary>
        public static RectTransform CreatePanel(string name, Transform parent, Color? background = null)
        {
            var rect = CreateRect(name, parent);
            var border = rect.gameObject.AddComponent<Image>();
            border.color = PanelBorder;
            // 패널은 보여주기만 한다. 레이캐스트 대상으로 두면 위에 겹친 다른 캔버스가
            // 버튼 클릭을 가로챌 수 있다. 클릭을 받는 건 버튼뿐이다.
            border.raycastTarget = false;

            var inner = CreateRect("Inner", rect);
            inner.anchorMin = Vector2.zero;
            inner.anchorMax = Vector2.one;
            inner.offsetMin = new Vector2(2f, 2f);
            inner.offsetMax = new Vector2(-2f, -2f);
            var fill = inner.gameObject.AddComponent<Image>();
            fill.color = background ?? PanelBackground;
            fill.raycastTarget = false;

            return rect;
        }

        public static Text CreateText(string name, Transform parent, int fontSize,
                                      TextAnchor anchor = TextAnchor.MiddleLeft, Color? color = null)
        {
            var rect = CreateRect(name, parent);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = Font;
            text.fontSize = fontSize;
            text.alignment = anchor;
            text.color = color ?? TextNormal;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>라벨이 들어간 버튼. 스프라이트 없이 단색 Image 로 만든다.</summary>
        public static Button CreateButton(string name, Transform parent, string label, int fontSize,
                                          Action onClick)
        {
            var rect = CreateRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = ButtonNormal;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            if (onClick != null) button.onClick.AddListener(() => onClick());

            var text = CreateText("Label", rect, fontSize, TextAnchor.MiddleCenter);
            text.text = label;
            var textRect = (RectTransform)text.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            return button;
        }

        public static void SetInteractable(Button button, bool interactable)
        {
            button.interactable = interactable;
            if (button.targetGraphic is Image image)
                image.color = interactable ? ButtonNormal : ButtonDisabled;
            var label = button.GetComponentInChildren<Text>();
            if (label != null) label.color = interactable ? TextNormal : TextDim;
        }

        public static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot,
                                 Vector2 position, Vector2 size)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }
}
