using ProjectMine.Economy;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 화면 상단 상태바 + 홀드 진행 바 + 게임 오버 표시.
    ///
    /// SPEC 7장: "UI 상단에 항상 표시: 부채 8,400 / 남은 기한 2년 4개월"
    /// 꾸미지 않는다. 텍스트와 막대뿐이다.
    /// </summary>
    public class HudView : MonoBehaviour
    {
        [Header("크기 (px, 1920x1080 기준)")]
        public float barHeight = 44f;
        public int statusFontSize = 24;
        public float holdBarWidth = 320f;
        public float holdBarHeight = 18f;

        public Color holdFillColor = new Color(1f, 0.78f, 0.15f);

        [Header("조준 안내 (파괴 불가 사유 / 설치 안내)")]
        public int blockerFontSize = 30;

        [Tooltip("어두운 배경 박스 위에 올리므로 밝은 색이어야 한다.")]
        public Color blockerColor = new Color(1f, 0.97f, 0.92f);

        /// <summary>
        /// 글자 뒤에 까는 반투명 박스.
        ///
        /// 배경이 흙(밝은 갈색) / 돌(회색) / 심층암(어두운 회청색) 으로 다 다르다.
        /// 글자색 하나로는 셋 다 대비를 낼 수 없어서 — 밝은 색은 흙 위에서, 어두운 색은
        /// 심층암 위에서 묻힌다 — 배경을 우리가 정하는 쪽으로 바꿨다.
        /// 박스가 깔리면 대비는 지형과 무관해진다.
        /// </summary>
        public Color blockerBackground = new Color(0f, 0f, 0f, 0.82f);

        /// <summary>박스가 글자보다 이만큼씩 넓다 (좌우 각각).</summary>
        public float blockerPadX = 24f;

        [Header("크로스헤어 (화면 정중앙)")]
        [Tooltip("십자 한 팔의 길이 (px). 작게 — 조준점만 잡아 주면 된다.")]
        public float crosshairArm = 7f;
        public float crosshairThickness = 2f;

        /// <summary>조준 대상(굴착 블록 또는 설치 칸)이 있을 때. 흰색에 가깝게.</summary>
        public Color crosshairAimedColor = new Color(1f, 1f, 1f, 0.90f);

        /// <summary>조준 대상이 없을 때(하늘·사거리 밖). 옅게 — 있다는 것만 알린다.</summary>
        public Color crosshairIdleColor = new Color(1f, 1f, 1f, 0.35f);

        Finances finances;
        GameClock clock;

        Canvas canvas;
        Text statusText;
        RectTransform holdRoot;
        RectTransform holdFill;
        Text holdLabel;
        RectTransform blockerRoot;
        Text blockerLabel;

        /// <summary>
        /// 안내 박스 높이. 30px 글자에 위아래 여백을 준 값이다.
        /// 한글 글리프는 fontSize 보다 위아래로 더 나가서 48 로는 테두리에 닿았다.
        /// </summary>
        const float BlockerBoxHeight = 54f;
        RectTransform gameOverRoot;
        Text gameOverText;
        RectTransform saveNoticeRoot;
        UnityEngine.UI.Text saveNoticeLabel;
        float saveNoticeUntil;
        const float SaveNoticeSeconds = 8f;

        RectTransform crosshairRoot;
        Image crosshairH;
        Image crosshairV;

        public Canvas Canvas => canvas;
        public string SaveNotice => saveNoticeRoot != null && saveNoticeRoot.gameObject.activeSelf ? saveNoticeLabel.text : "";

        public void Bind(Finances target, GameClock gameClock)
        {
            if (finances != null) finances.Changed -= Refresh;
            finances = target;
            clock = gameClock;
            if (finances != null) finances.Changed += Refresh;

            EnsureBuilt();
            Refresh();
        }

        void OnDestroy()
        {
            if (finances != null) finances.Changed -= Refresh;
        }

        void Update()
        {
            if (saveNoticeRoot != null && saveNoticeRoot.gameObject.activeSelf && Time.unscaledTime >= saveNoticeUntil)
                saveNoticeRoot.gameObject.SetActive(false);
        }

        public void ShowSaveNotice(string message)
        {
            EnsureBuilt();
            if (saveNoticeRoot == null)
            {
                saveNoticeRoot = UiFactory.CreatePanel("SaveNotice", transform);
                var top = new Vector2(0.5f, 1f);
                UiFactory.Place(saveNoticeRoot, top, top, new Vector2(0f, -barHeight - 16f), new Vector2(860f, 124f));
                saveNoticeLabel = UiFactory.CreateText("SaveNoticeText", saveNoticeRoot, 23, TextAnchor.MiddleCenter);
                saveNoticeLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
                var labelRect = (RectTransform)saveNoticeLabel.transform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.offsetMin = new Vector2(20f, 10f);
                labelRect.offsetMax = new Vector2(-20f, -10f);
            }
            saveNoticeLabel.text = message;
            saveNoticeUntil = Time.unscaledTime + SaveNoticeSeconds;
            saveNoticeRoot.gameObject.SetActive(true);
        }

        /// <summary>배치모드 스크린샷용. Overlay 캔버스는 RenderTexture 캡처에 안 나온다.</summary>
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
            canvas = UiFactory.CreateCanvas(gameObject);

            // --- 상단 상태바 ---
            var bar = UiFactory.CreatePanel("StatusBar", transform);
            bar.anchorMin = new Vector2(0f, 1f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.offsetMin = new Vector2(0f, -barHeight);
            bar.offsetMax = new Vector2(0f, 0f);

            statusText = UiFactory.CreateText("StatusText", bar, statusFontSize, TextAnchor.MiddleCenter);
            var statusRect = (RectTransform)statusText.transform;
            statusRect.anchorMin = Vector2.zero;
            statusRect.anchorMax = Vector2.one;
            statusRect.offsetMin = new Vector2(16f, 0f);
            statusRect.offsetMax = new Vector2(-16f, 0f);

            // --- 홀드 진행 바 (화면 중앙 아래, 인벤 위) ---
            holdRoot = UiFactory.CreatePanel("HoldBar", transform);
            UiFactory.Place(holdRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                            new Vector2(0f, 210f), new Vector2(holdBarWidth, holdBarHeight));

            holdFill = UiFactory.CreateRect("Fill", holdRoot);
            holdFill.anchorMin = new Vector2(0f, 0f);
            holdFill.anchorMax = new Vector2(0f, 1f);
            holdFill.pivot = new Vector2(0f, 0.5f);
            holdFill.offsetMin = new Vector2(3f, 3f);
            holdFill.offsetMax = new Vector2(3f, -3f);
            var fillImage = holdFill.gameObject.AddComponent<Image>();
            fillImage.color = holdFillColor;
            fillImage.raycastTarget = false;

            holdLabel = UiFactory.CreateText("HoldLabel", transform, 20, TextAnchor.MiddleCenter);
            UiFactory.Place((RectTransform)holdLabel.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                            new Vector2(0f, 236f), new Vector2(420f, 26f));

            HideHold();

            // --- 크로스헤어 (화면 정중앙) ---
            // 조준 설치로 바뀐 뒤 화면 중앙을 잡기 어렵다. 굴착도 같은 레이를 쓰므로 늘 표시한다.
            // 가로·세로 막대 두 개뿐이다. 중앙 픽셀은 두 막대가 겹쳐 가장 진하다.
            crosshairRoot = UiFactory.CreateRect("Crosshair", transform);
            UiFactory.Place(crosshairRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(crosshairArm * 2f, crosshairArm * 2f));
            crosshairH = CrosshairBar("H", new Vector2(crosshairArm * 2f, crosshairThickness));
            crosshairV = CrosshairBar("V", new Vector2(crosshairThickness, crosshairArm * 2f));
            SetCrosshairAimed(false);

            // --- 조준 안내 (화면 중앙 하단, 홀드 바 위) ---
            // 빨간 하이라이트만으로는 "왜" 못 파는지 알 수 없어 버그로 오해받는다.
            // 꾸미지 않는다 — 글자와, 글자가 읽히게 하는 박스뿐이다.
            blockerRoot = UiFactory.CreateRect("BlockerNotice", transform);
            var blockerBox = blockerRoot.gameObject.AddComponent<Image>();
            blockerBox.color = blockerBackground;
            blockerBox.raycastTarget = false;
            UiFactory.Place(blockerRoot, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                            new Vector2(0f, 272f), new Vector2(560f, BlockerBoxHeight));

            blockerLabel = UiFactory.CreateText("BlockerLabel", blockerRoot, blockerFontSize,
                                                TextAnchor.MiddleCenter, blockerColor);
            var blockerRect = (RectTransform)blockerLabel.transform;
            blockerRect.anchorMin = Vector2.zero;
            blockerRect.anchorMax = Vector2.one;
            blockerRect.offsetMin = Vector2.zero;
            blockerRect.offsetMax = Vector2.zero;

            blockerRoot.gameObject.SetActive(false);

            // --- 게임 오버 ---
            gameOverRoot = UiFactory.CreatePanel("GameOver", transform, new Color(0.25f, 0.02f, 0.02f, 0.92f));
            UiFactory.Place(gameOverRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(680f, 180f));

            gameOverText = UiFactory.CreateText("GameOverText", gameOverRoot, 30, TextAnchor.MiddleCenter);
            var goRect = (RectTransform)gameOverText.transform;
            goRect.anchorMin = Vector2.zero;
            goRect.anchorMax = Vector2.one;
            goRect.offsetMin = Vector2.zero;
            goRect.offsetMax = Vector2.zero;

            gameOverRoot.gameObject.SetActive(false);
        }

        public void Refresh()
        {
            if (statusText == null || finances == null) return;

            string term = clock != null ? GameClock.FormatTerm(clock.RemainingDays) : "-";
            string date = clock != null ? clock.FormatDate() : "-";

            // 기한이 지나면 "남은 기한 기한 만료" 처럼 겹쳐 읽히므로 문구를 나눈다.
            string termPart = clock != null && clock.TermExpired ? "기한 만료" : $"남은 기한 {term}";

            statusText.text = finances.IsDebtCleared
                ? $"소지금 {finances.Money:N0}    부채 없음 (챕터1 클리어)    {date}"
                : $"소지금 {finances.Money:N0}    부채 {finances.Debt:N0}    {termPart}    {date}";

            if (gameOverRoot != null)
            {
                bool bankrupt = finances.IsBankrupt;
                gameOverRoot.gameObject.SetActive(bankrupt);
                if (bankrupt)
                    gameOverText.text = $"게임 오버 — 파산\n기한 내에 부채 {finances.Debt:N0} 을 갚지 못했다";
            }
        }

        /// <summary>홀드 진행 표시. 굴착 하이라이트와 같은 노란색 계열을 쓴다.</summary>
        Image CrosshairBar(string name, Vector2 size)
        {
            var rect = UiFactory.CreateRect(name, crosshairRoot);
            UiFactory.Place(rect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.raycastTarget = false;   // 화면 한가운데 판이 클릭을 먹으면 안 된다
            return image;
        }

        /// <summary>조준 대상이 있으면 진하게, 없으면 옅게. SurfaceInteractor 가 매 프레임 부른다.</summary>
        public void SetCrosshairAimed(bool aimed)
        {
            if (crosshairH == null) return;
            CrosshairAimed = aimed;
            var color = aimed ? crosshairAimedColor : crosshairIdleColor;
            crosshairH.color = color;
            crosshairV.color = color;
        }

        /// <summary>모달(상점·인벤·ESC 메뉴)이 열려 커서가 풀리면 숨긴다. UiGate 가 부른다.</summary>
        public void SetCrosshairVisible(bool visible)
        {
            EnsureBuilt();
            crosshairRoot.gameObject.SetActive(visible);
        }

        public bool CrosshairAimed { get; private set; }
        public bool CrosshairVisible => crosshairRoot != null && crosshairRoot.gameObject.activeSelf;
        public RectTransform CrosshairRect { get { EnsureBuilt(); return crosshairRoot; } }
        public Color CrosshairColor => crosshairH != null ? crosshairH.color : Color.clear;

        public void ShowHold(string label, float progress01)
        {
            EnsureBuilt();
            holdRoot.gameObject.SetActive(true);
            holdLabel.gameObject.SetActive(true);
            holdLabel.text = label;

            float inner = holdBarWidth - 6f;
            holdFill.sizeDelta = new Vector2(inner * Mathf.Clamp01(progress01), holdFill.sizeDelta.y);
        }

        public void HideHold()
        {
            if (holdRoot == null) return;
            holdRoot.gameObject.SetActive(false);
            holdLabel.gameObject.SetActive(false);
        }

        /// <summary>조준 안내를 띄운다. 빈 문자열이면 감춘다.</summary>
        public void ShowBlocker(string message)
        {
            EnsureBuilt();
            if (string.IsNullOrEmpty(message))
            {
                HideBlocker();
                return;
            }
            blockerRoot.gameObject.SetActive(true);
            blockerLabel.text = message;

            // 박스를 글자에 맞춘다. 고정 폭으로 두면 짧은 문구("곡괭이 필요")에 검은 띠가
            // 길게 남고, 긴 문구("휴대용 추출기 설치 (Q)   R = 변경")는 박스 밖으로 삐져나온다.
            blockerRoot.sizeDelta = new Vector2(blockerLabel.preferredWidth + blockerPadX * 2f,
                                                BlockerBoxHeight);
        }

        public void HideBlocker()
        {
            if (blockerRoot == null) return;
            blockerRoot.gameObject.SetActive(false);
        }

        /// <summary>테스트/진단용.</summary>
        public string StatusText => statusText != null ? statusText.text : null;
        public bool GameOverVisible => gameOverRoot != null && gameOverRoot.gameObject.activeSelf;
        public bool HoldVisible => holdRoot != null && holdRoot.gameObject.activeSelf;
        public bool BlockerVisible => blockerRoot != null && blockerRoot.gameObject.activeSelf;
        public string BlockerText => BlockerVisible ? blockerLabel.text : "";

        /// <summary>안내 박스 크기. 글자가 박스 밖으로 나가지 않는지 테스트가 잰다.</summary>
        public Vector2 BlockerBoxSize => blockerRoot != null ? blockerRoot.sizeDelta : Vector2.zero;
        public float BlockerTextWidth => blockerLabel != null ? blockerLabel.preferredWidth : 0f;
        public int BlockerFontSize => blockerLabel != null ? blockerLabel.fontSize : 0;
    }
}
