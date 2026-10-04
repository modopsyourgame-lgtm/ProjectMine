using System;
using System.Collections.Generic;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.UI;

namespace ProjectMine.UI
{
    /// <summary>
    /// 상점/은행 패널. 목록과 버튼, 텍스트만 있다. 꾸미지 않는다.
    ///
    /// 2열. 왼쪽 = 판매(광석·사금) + 대출 상환, 오른쪽 = 장비(ShopCatalog 순회).
    /// 오른쪽은 하드코딩이 아니라 ShopCatalog.All 을 도는 것이라,
    /// 카탈로그에 상품을 추가하면 UI 에 저절로 나온다.
    /// </summary>
    public class ShopView : MonoBehaviour, IModalView
    {
        const int TitleFont = 26;
        const int RowFont = 20;
        // 2d-1 에서 34 -> 30 으로 줄였다 — 정밀좌·정밀우 2행 + 판매기 1행이 늘면서 패널이 화면
        // 해상도(1080, ShopView.PanelHeight 위 주석 참고)를 넘기 시작해 행 자체를 줄여야 했다.
        // 2e-2 에서 30 -> 28: 금고·컨테이너 2행이 더 늘어 다시 1080 을 넘겼다(구간 제목 32→28, 구간 간격 6→4 도 같이).
        // B-2 에서 28 -> 27: 평탄화 도구 1행이 "곡괭이" 구획에 늘어 1048 + 28 = 1076 이 될 판이었다(패널 1060 초과). 패널을 1080 까지 올리면
        // 화면 위·아래 여백이 0 이 되고 이 자리가 마지막이다(아래 주석) — 행 30개가 1px 씩 줄어 ContentHeight 가 1046 (패널 1060 안, 여유 14px)이다.
        // Text 가 세로 Overflow 라 글자는 안 잘리고 버튼(RowHeight-4)만 24→23px 가 된다.
        const float RowHeight = 27f;
        const float SectionTitleHeight = 28f;
        const float SectionGap = 4f;
        const float ColumnWidth = 560f;
        const float RightColumnX = 600f;

        /// <summary>
        /// 오른쪽(장비) 열은 왼쪽보다 넓다. 추출기 행에 산출 속도와 가득 차는 시간이 들어가면서
        /// 문구가 길어졌다. 폭이 모자라면 글자가 구매 버튼 밑으로 흘러 들어간다
        /// (Text 가 Overflow 라 잘리는 대신 삐져나온다).
        /// </summary>
        const float RightColumnWidth = 1000f;

        /// <summary>
        /// 오른쪽 버튼 묶음이 차지하는 폭 (구매 / 구매 x10 / 판매).
        /// 행 글자의 오른쪽 여백을 이 값에서 뽑는다 — 숫자를 따로 적어 두면 버튼을 옮길 때마다
        /// 글자가 버튼 밑으로 흘러 들어간다(실제로 x10 버튼을 넣자 추출기 행이 그렇게 됐다).
        /// </summary>
        const float RightButtonsWidth = 400f + 8f;
        const float PanelWidth = RightColumnX + RightColumnWidth;   // 1,460

        // 왼쪽 열 판매 버튼 x. 패널 오른쪽이 아니라 왼쪽 열 안에 붙여야
        // 패널 폭이 바뀔 때 오른쪽 장비 열을 침범하지 않는다.
        const float SellAllX = ColumnWidth - 160f - 8f;
        const float SellOneX = SellAllX - 84f - 8f;
        /// <summary>
        /// 2b 컨베이어 구획(제목 + 6행)이 붙어 620 으로는 116px 이 잘렸다.
        /// 넘침을 눈이 아니라 테스트가 잡도록 ContentHeight 를 노출한다.
        /// </summary>
        // **주의 — UiFactory.CreateCanvas 의 CanvasScaler 는 referenceResolution 이 1920x1080 이다.**
        // 이 패널은 그 좌표계 안에서 그려지므로, 실제 화면 해상도와 무관하게 1080 을 넘기면
        // 화면 위·아래로 잘려 나간다(패널 자기 크기가 ContentHeight 보다 큰지 보는 테스트만으로는
        // 못 잡는다 — 그건 "패널 안에 다 들어가는가" 지 "패널이 화면 안에 들어가는가" 가 아니다).
        // 2d-1 에서 컨베이어 2행(정밀좌·정밀우)이 늘고 판매기는 상자 구획에 얹었다(SectionTitle "상자").
        // 그래도 실측 1076px 로 1060 을 넘겨, 이번엔 패널만 키우는 대신 RowHeight(34→30)와 구획 사이
        // 간격(10→6)을 줄여 내용 자체를 줄였다 — 패널을 계속 키우면 언젠가 1080 천장에 막힌다.
        // 2d-2 에서 용광로·주조기·조합기 3행이 늘었다. 새 구획을 열지 않고 "추출기" 구획에 얹었는데도
        // (ShopCatalog.SectionTitle 주석 참고) 90px 이 늘어 1000 을 다시 넘겼다 — 패널을 1060 으로 올린다.
        // 2e-1 에서 오른쪽엔 드릴 1행, 왼쪽엔 판매 목록에 다이아몬드·에메랄드 2행이 늘어 패널을 1150 으로 올렸는데,
        // **그게 1080 을 넘어 실제 화면에서는 위·아래가 잘렸다**(테스트가 못 잡았다 — 배치모드 스크린샷은 카메라 공간
        // 캔버스라 이 스케일러를 안 거친다). 2e-2 가 발견해 고쳤다: 행 28·제목 28·간격 4 로 줄여 금고·컨테이너 2행까지
        // 담고도 ContentHeight 가 1052 다. 패널은 그보다 조금 큰 1060 — **1080 을 넘지 않는 것은 이제 테스트가 본다**
        // (ShopCatalogTests, UiFactory.ReferenceHeight 와 비교).
        // 오른쪽 열이 또 늘면 이 값을 올리지 말고 행·간격을 더 줄이거나 열을 나눠라 — 올리는 쪽은 1080 에서 끝난다.
        // 2e-2 후속에서 언로더 1행(28px)이 늘어 ContentHeight 가 1080 이 될 판이었다 — 행·간격을 더 줄이는 대신 "광산수레" 구획(상품 1개가
        // 제목 28 + 간격 4 를 통째로 먹었다)을 "레일" 구획으로 합쳤다(ShopCatalog.SectionTitle): 1052 + 28 - 32 = 1048.
        // B-2: 평탄화 도구 1행(+28 = 1076)은 RowHeight 28 -> 27 로 받았다 (60 + 제목 5x28 + 행 30x27 + 간격 5x4 + 16 = 1046).
        const float PanelHeight = 1060f;

        /// <summary>상점이 사는 것 = 광석 전부(ItemDatabase.Ores) — Shop.SellEverything 이 도는 목록과 같은 것이다.</summary>
        static readonly ItemType[] SellableItems = ItemDatabase.Ores;

        Shop shop;
        Inventory inventory;
        Finances finances;
        PickaxeRack rack;

        Canvas canvas;
        RectTransform panel;
        Text headerText;
        readonly Dictionary<ItemType, Text> sellLabels = new Dictionary<ItemType, Text>();
        readonly Dictionary<ItemType, Button> sellButtons = new Dictionary<ItemType, Button>();
        readonly Dictionary<ItemType, Button> sellOneButtons = new Dictionary<ItemType, Button>();
        // 카탈로그 기반 장비 행. 곡괭이·수레·추출기·상자를 한 사전에 담는다.
        // 키는 ShopGood.Id 라 새 상품이 늘어도 코드가 그대로다.
        readonly Dictionary<string, Text> goodLabels = new Dictionary<string, Text>();
        readonly Dictionary<string, Button> goodBuyButtons = new Dictionary<string, Button>();
        readonly Dictionary<string, Button> goodSellButtons = new Dictionary<string, Button>();
        readonly Dictionary<string, Button> goodBulkButtons = new Dictionary<string, Button>();

        /// <summary>
        /// 오른쪽 열이 실제로 쓴 세로 길이. 패널 높이를 넘으면 마지막 행들이 패널 밖으로 나간다.
        /// 눈으로는 "왜 대형 추출기가 안 보이지" 로만 보이므로 테스트가 이 값을 직접 잰다.
        /// </summary>
        public float ContentHeight { get; private set; }
        public float PanelHeightValue => PanelHeight;
        readonly List<(Button button, int amount)> repayButtons = new List<(Button, int)>();
        Text repayLabel;

        // --- 카탈로그 접근자. 테스트가 ShopCatalog.All 을 돌며 이걸로 버튼을 찾는다. ---
        /// <summary>대량 구매 버튼. 없는 상품이면 null.</summary>
        public Button BulkBuyButtonOf(in ShopGood good) =>
            goodBulkButtons.TryGetValue(good.Id, out var b) ? b : null;

        public Button BuyButtonOf(in ShopGood good)
        {
            EnsureBuilt();
            return goodBuyButtons.TryGetValue(good.Id, out var b) ? b : null;
        }

        public Button SellButtonOf(in ShopGood good)
        {
            EnsureBuilt();
            return goodSellButtons.TryGetValue(good.Id, out var b) ? b : null;
        }

        /// <summary>행 라벨 자체. 글자가 칸 폭 안에 드는지 재려면 Text 가 필요하다.</summary>
        public Text GoodLabelOf(in ShopGood good) =>
            goodLabels.TryGetValue(good.Id, out var label) ? label : null;

        public string RowTextOf(in ShopGood good)
        {
            EnsureBuilt();
            return goodLabels.TryGetValue(good.Id, out var t) ? t.text : null;
        }

        public Button CartBuyButton => BuyButtonOf(new ShopGood(ShopGoodKind.Minecart));
        public string CartText => RowTextOf(new ShopGood(ShopGoodKind.Minecart));

        public bool IsOpen { get; private set; }
        public Canvas Canvas => canvas;

        public void Bind(Shop target, Inventory inv, Finances fin, PickaxeRack pickaxes)
        {
            shop = target;
            inventory = inv;
            finances = fin;
            rack = pickaxes;

            EnsureBuilt();
            Close();
        }

        /// <summary>배치모드 스크린샷용.</summary>
        public void UseCameraSpace(Camera target)
        {
            EnsureBuilt();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = target;
            canvas.planeDistance = 1f;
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

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        void EnsureBuilt()
        {
            if (canvas != null) return;
            canvas = UiFactory.CreateCanvas(gameObject, sortingOrder: 10);

            panel = UiFactory.CreatePanel("ShopPanel", transform);
            UiFactory.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            Vector2.zero, new Vector2(PanelWidth, PanelHeight));

            float y = -16f;

            headerText = AddLine("Header", TitleFont, ref y, 36f);
            y -= 8f;

            AddLine("SellTitle", TitleFont, ref y, SectionTitleHeight).text = "— 판매 —";
            foreach (var item in SellableItems)
            {
                var label = AddLine($"Sell_{item}", RowFont, ref y, RowHeight, rightInset: PanelWidth - SellOneX + 8f);
                sellLabels[item] = label;

                var captured = item;

                // 개당 판매(-1) 와 전량 판매를 한 행에 나란히 둔다. 왼쪽이 -1, 오른쪽이 전부.
                var one = UiFactory.CreateButton($"SellOneBtn_{item}", panel, "-1", RowFont,
                                                 () => { shop.SellOne(captured); Refresh(); });
                UiFactory.Place((RectTransform)one.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                new Vector2(SellOneX, y + RowHeight), new Vector2(84f, RowHeight - 4f));
                sellOneButtons[item] = one;

                var button = UiFactory.CreateButton($"SellBtn_{item}", panel, "전부 판매", RowFont,
                                                    () => { shop.SellAll(captured); Refresh(); });
                UiFactory.Place((RectTransform)button.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                new Vector2(SellAllX, y + RowHeight), new Vector2(160f, RowHeight - 4f));
                sellButtons[item] = button;
            }

            // --- 오른쪽 열: 장비. ShopCatalog 를 그대로 돌기 때문에 상품을 추가하면 여기 저절로 뜬다. ---
            float ry = -16f - 36f - 8f;   // 헤더 아래에서 시작
            foreach (var section in ShopCatalog.Sections)
            {
                AddRightLine($"{section}Title", TitleFont, ref ry, SectionTitleHeight).text =
                    $"— {new ShopGood(section).SectionTitle} —";

                foreach (var good in ShopCatalog.Of(section))
                {
                    var captured = good;
                    var label = AddRightLine($"Good_{good.Id}", RowFont, ref ry, RowHeight, rightInset: RightButtonsWidth);
                    goodLabels[good.Id] = label;

                    var buy = UiFactory.CreateButton($"BuyBtn_{good.Id}", panel, "구매", RowFont,
                                                     () => { BuyGood(captured); Refresh(); });
                    PlaceRight((RectTransform)buy.transform, -290f, ry + RowHeight, 110f);
                    goodBuyButtons[good.Id] = buy;

                    // 컨베이어는 라인 하나에 수십 개가 들어간다. 클릭당 1개면 상점에서 100번을 눌러야 한다.
                    if (good.BulkBuy)
                    {
                        var bulk = UiFactory.CreateButton(
                            $"BuyBulkBtn_{good.Id}", panel, $"구매 x{ShopGood.BulkAmount}", RowFont,
                            () => { shop.Buy(captured, ShopGood.BulkAmount); Refresh(); });
                        PlaceRight((RectTransform)bulk.transform, -152f, ry + RowHeight, 130f);
                        goodBulkButtons[good.Id] = bulk;
                    }

                    var sell = UiFactory.CreateButton($"SellBtn_{good.Id}", panel, "판매(70%)", RowFont,
                                                      () => { shop.Sell(captured); Refresh(); });
                    PlaceRight((RectTransform)sell.transform, -14f, ry + RowHeight, 130f);
                    goodSellButtons[good.Id] = sell;
                }
                ry -= SectionGap;
            }
            ContentHeight = -ry + 16f;   // ry 는 음수로 내려간다. 아래 여백을 더해 실제 사용 높이로.

            y -= 12f;
            AddLine("RepayTitle", TitleFont, ref y, SectionTitleHeight).text = "— 대출 상환 (이자 없음) —";
            repayLabel = AddLine("RepayLabel", RowFont, ref y, RowHeight);

            float bx = 24f;
            foreach (int amount in new[] { 100, 1000, 10000 })
            {
                int captured = amount;
                string caption = amount >= 10000 ? "전액 상환" : $"{amount:N0} 상환";
                var button = UiFactory.CreateButton($"RepayBtn_{amount}", panel, caption, RowFont,
                                                    () => { shop.Repay(captured); Refresh(); });
                UiFactory.Place((RectTransform)button.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                new Vector2(bx, y), new Vector2(180f, RowHeight));
                repayButtons.Add((button, amount));
                bx += 192f;
            }
            y -= RowHeight + 12f;

            AddLine("Hint", RowFont, ref y, RowHeight, color: UiFactory.TextDim).text =
                "E 또는 ESC 로 닫기";

            panel.gameObject.SetActive(false);
        }

        /// <summary>전 상품이 Shop.Buy 한 경로다 — 수레도 인벤 아이템이라(4-1) 다르지 않다.</summary>
        void BuyGood(in ShopGood good) => shop.Buy(good);

        /// <summary>오른쪽 열에 한 줄. 왼쪽 열(AddLine)과 x 기준이 다르다.</summary>
        Text AddRightLine(string name, int fontSize, ref float y, float height, float rightInset = 24f)
        {
            var text = UiFactory.CreateText(name, panel, fontSize, TextAnchor.MiddleLeft);
            UiFactory.Place((RectTransform)text.transform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                            new Vector2(RightColumnX, y),
                            new Vector2(RightColumnWidth - rightInset, height));
            y -= height;
            return text;
        }

        void PlaceRight(RectTransform rect, float rightOffset, float y, float width)
        {
            UiFactory.Place(rect, new Vector2(1f, 1f), new Vector2(1f, 1f),
                            new Vector2(rightOffset, y), new Vector2(width, RowHeight - 4f));
        }

        Text AddLine(string name, int fontSize, ref float y, float height,
                     float rightInset = 24f, Color? color = null)
        {
            var text = UiFactory.CreateText(name, panel, fontSize, TextAnchor.MiddleLeft, color);
            var rect = (RectTransform)text.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.offsetMin = new Vector2(24f, 0f);
            rect.offsetMax = new Vector2(-rightInset, 0f);
            rect.anchoredPosition = new Vector2(24f, y);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
            y -= height;
            return text;
        }

        public void Refresh()
        {
            if (headerText == null || shop == null) return;

            headerText.text = $"상점 / 은행      소지금 {finances.Money:N0}      부채 {finances.Debt:N0}";

            foreach (var item in SellableItems)
            {
                // 상점 앞에 수레를 세워 뒀으면 그 안의 것까지 센다. 실제로 파는 개수와 표시가 같아야 한다.
                int count = shop.CountAvailable(item);
                int mine = inventory.TotalCount(item);
                int unit = PriceTable.SellPrice(item);
                string fromCart = count > mine ? $"  (수레 {count - mine})" : "";
                // 문구가 길면 오른쪽 -1 버튼 밑으로 흘러 들어간다 (Text 가 Overflow 라 잘리지 않는다).
                sellLabels[item].text =
                    $"{ItemDatabase.DisplayName(item),-4}{count,4}개 x{unit,3} = {count * unit,6:N0}{fromCart}";
                UiFactory.SetInteractable(sellButtons[item], count > 0);
                UiFactory.SetInteractable(sellOneButtons[item], count > 0);
            }

            foreach (var good in ShopCatalog.All)
            {
                int owned = shop.OwnedCount(good);
                string state = good.Stackable
                    ? (owned > 0 ? $"보유 {owned}개" : "미보유")
                    : (owned > 0 ? "보유" : "미보유");

                // 곡괭이는 장착 여부까지 보여준다
                if (good.Kind == ShopGoodKind.Pickaxe && rack.Equipped == (PickaxeTier)good.Variant)
                    state = "장착 중";

                // 추출기는 가격만 보면 티어 간에 뭐가 다른지 알 수 없다.
                // 숫자는 ExtractorSpec 에서 계산해서 온다 — 속도를 바꾸면 여기도 따라온다.
                string extra = good.Kind switch
                {
                    ShopGoodKind.Pickaxe => $"{((PickaxeTier)good.Variant).SpeedMultiplier():0.#}x",
                    ShopGoodKind.Extractor =>
                        $"{ExtractorSpec.RateText((ExtractorTier)good.Variant)}  " +
                        $"{ExtractorSpec.ShopFillText((ExtractorTier)good.Variant)}",
                    ShopGoodKind.Minecart => $"{Inventory.MinecartSlotCount}칸 · 레일 위에 설치",
                    ShopGoodKind.StorageBox => $"{StorageSpec.SlotCount((StorageTier)good.Variant)}칸",
                    ShopGoodKind.Conveyor => $"초당 {ConveyorSpec.ItemsPerSecond:0.#}개",
                    ShopGoodKind.Rail => (RailKind)good.Variant == RailKind.Ramp ? "한 칸에 1블록 오름" : "수레 자동 주행",
                    ShopGoodKind.Lever => "수레 출발/호출",
                    ShopGoodKind.Dock => (DockMode)good.Variant == DockMode.Load ? "벨트·상자 → 수레" : "수레 → 벨트·상자",
                    ShopGoodKind.Furnace => $"초당 {FurnaceSpec.MeltRate:0.#}개 녹임",
                    ShopGoodKind.Caster => $"초당 {FurnaceSpec.CastRate:0.#}개 주조",
                    ShopGoodKind.Combiner => $"초당 {FurnaceSpec.CombineRate:0.#}개 조합",
                    ShopGoodKind.Unloader => $"초당 {Unloader.ItemsPerSecond:0.#}개 · 저장고 → 벨트",
                    ShopGoodKind.Flattener => "칸 바닥 채움 · 위 비움",
                    _ => "",
                };

                // 인벤이 가득 차서 못 사는 것은 "돈 부족" 과 다르다 — 이유를 옆에 붙인다.
                string block = shop.BuyBlockReason(good);
                if (block == "인벤 가득") state += "  (인벤 가득)";

                goodLabels[good.Id].text =
                    $"{good.DisplayName,-8}가격 {good.Price,6:N0}   {extra}   {state}";

                UiFactory.SetInteractable(goodBuyButtons[good.Id], shop.CanBuy(good));
                UiFactory.SetInteractable(goodSellButtons[good.Id], shop.CanSell(good));
                if (goodBulkButtons.TryGetValue(good.Id, out var bulk))
                    UiFactory.SetInteractable(bulk, shop.CanBuy(good));

                var sellLabel = goodSellButtons[good.Id].GetComponentInChildren<Text>();
                if (sellLabel != null) sellLabel.text = $"판매 {good.Resale:N0}";
            }

            repayLabel.text = finances.IsDebtCleared
                ? "부채를 전부 갚았다."
                : $"남은 부채 {finances.Debt:N0}   /   지금 갚을 수 있는 금액 {finances.RepayAllAmount:N0}";

            foreach (var (button, amount) in repayButtons)
                UiFactory.SetInteractable(button,
                    !finances.IsDebtCleared && finances.Money > 0 && amount > 0);
        }

        /// <summary>테스트/진단용: 버튼 자체. 실제 클릭 시뮬레이션에 쓴다.</summary>
        public Button SellButton(ItemType type) => sellButtons.TryGetValue(type, out var b) ? b : null;
        public Button SellOneButton(ItemType type) => sellOneButtons.TryGetValue(type, out var b) ? b : null;
        public Button BuyButton(PickaxeTier tier) =>
            BuyButtonOf(new ShopGood(ShopGoodKind.Pickaxe, (int)tier));
        public Button TierSellButton(PickaxeTier tier) =>
            SellButtonOf(new ShopGood(ShopGoodKind.Pickaxe, (int)tier));
        public Button RepayButton(int index) =>
            index >= 0 && index < repayButtons.Count ? repayButtons[index].button : null;

        /// <summary>테스트/진단용: 버튼에 실제로 찍힌 글자.</summary>
        public string SellButtonText(ItemType type) =>
            sellButtons.TryGetValue(type, out var b) ? b.GetComponentInChildren<Text>().text : null;

        public string SellOneButtonText(ItemType type) =>
            sellOneButtons.TryGetValue(type, out var b) ? b.GetComponentInChildren<Text>().text : null;

        public string BuyButtonTextOf(in ShopGood good)
        {
            var b = BuyButtonOf(good);
            if (b == null) return null;
            var t = b.GetComponentInChildren<Text>();
            return t != null ? t.text : null;
        }

        public string BuyButtonText(PickaxeTier tier) =>
            BuyButtonTextOf(new ShopGood(ShopGoodKind.Pickaxe, (int)tier));

        public int RepayButtonCount => repayButtons.Count;

        public string RepayButtonText(int index) =>
            index >= 0 && index < repayButtons.Count
                ? repayButtons[index].button.GetComponentInChildren<Text>().text
                : null;

        /// <summary>테스트/진단용.</summary>
        public string HeaderText => headerText != null ? headerText.text : null;
        public string SellRowText(ItemType type) => sellLabels.TryGetValue(type, out var t) ? t.text : null;
        public string TierRowText(PickaxeTier tier) =>
            RowTextOf(new ShopGood(ShopGoodKind.Pickaxe, (int)tier));
        public string RepayText => repayLabel != null ? repayLabel.text : null;
    }
}
