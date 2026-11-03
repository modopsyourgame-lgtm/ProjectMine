using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 상점의 **광산 입구 행**(왼쪽 열, 카탈로그 상품이 아님)이 진짜 GameBootstrap 위에서 월드·야드와 이어지는 곳:
    ///  - 행 문구·버튼 상태 (미보유 / 보유 중 / 앞 단계 필요 / 돈 부족) 와 사유 줄 (월드가 거부하는 이유가 돈 부족보다 먼저)
    ///  - 실제 클릭(레이캐스트 포함)으로 사면 지형이 파이고 돈이 빠지고 열려 있는 상점 UI 가 새로 그려진다
    ///  - 패널 높이: 오른쪽 열 ContentHeight 와 **왼쪽 열 LeftContentHeight** 둘 다 패널 안, 패널은 1080 안 / 행 문구가 라벨 폭 안
    ///  - 카탈로그(ShopCatalog.All)에는 입구 확장이 없다
    /// Shop 로직 자체(순서·돈·원자성)는 EditMode 의 EconomyTests, 통과/불통은 EntrancePassageTests 가 본다.
    /// </summary>
    public class EntranceShopTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        ShopView View => bootstrap.ShopView;
        VoxelWorld World => bootstrap.World;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        IEnumerator OpenShop()
        {
            View.Open();
            yield return null;
            yield return null;   // 캔버스 레이아웃이 라벨 rect 를 확정한다
        }

        static void Click(Button button)
        {
            Assert.IsTrue(button != null && button.gameObject.activeInHierarchy, "버튼이 없거나 꺼져 있다");
            Assert.IsTrue(button.interactable, "눌 수 없는 버튼이다");
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
        }

        // ── 행 문구와 버튼 ──────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 시작_상태의_입구_행은_1단계고_2단계는_돈이_없어_못_산다()
        {
            yield return OpenShop();

            var sb = new StringBuilder("[검증] 상점 광산 입구 행 — 시작 상태 (소지금 0)\n");
            sb.AppendLine($"        현재 줄: \"{View.EntranceInfoText}\"");
            for (int stage = 2; stage <= 3; stage++)
                sb.AppendLine($"        {stage}단계 행: \"{View.EntranceRowText(stage)}\"  구매 버튼 {(View.EntranceBuyButton(stage).interactable ? "켜짐" : "꺼짐")}");
            sb.AppendLine($"        사유 줄: \"{View.EntranceStatusText}\"");
            Debug.Log(sb.ToString());

            StringAssert.Contains("1/3단계", View.EntranceInfoText);
            StringAssert.Contains(EntranceStages.Name(1), View.EntranceInfoText);
            StringAssert.Contains(EntranceStages.Name(2), View.EntranceRowText(2));
            StringAssert.Contains(EntranceStages.Price(2).ToString("N0"), View.EntranceRowText(2));
            StringAssert.Contains(Shop.EntranceNoMoney, View.EntranceRowText(2));
            StringAssert.Contains(EntranceStages.Name(3), View.EntranceRowText(3));
            StringAssert.Contains(EntranceStages.Price(3).ToString("N0"), View.EntranceRowText(3));
            StringAssert.Contains(Shop.EntranceNeedsPrevious, View.EntranceRowText(3));
            Assert.IsFalse(View.EntranceBuyButton(2).interactable, "돈이 없는데 2단계 구매 버튼이 켜져 있다");
            Assert.IsFalse(View.EntranceBuyButton(3).interactable, "앞 단계가 없는데 3단계 구매 버튼이 켜져 있다");
            StringAssert.Contains($"{EntranceStages.Price(2):N0}", View.EntranceStatusText, "돈 부족 안내에 필요한 금액이 없다");
        }

        [UnityTest]
        public IEnumerator 클릭으로_2단계와_3단계를_차례로_사면_지형이_파이고_돈이_빠지고_행이_바뀐다()
        {
            bootstrap.Finances.Earn(10000);
            yield return OpenShop();
            Assert.IsTrue(View.EntranceBuyButton(2).interactable, "돈이 있는데 2단계 구매 버튼이 꺼져 있다");
            Assert.IsFalse(View.EntranceBuyButton(3).interactable, "2단계를 안 샀는데 3단계 버튼이 켜져 있다");
            StringAssert.Contains("폭 2.2m x 높이 2.2m", View.EntranceStatusText, "구매 전 안내에 열릴 문 크기가 없다");

            int moneyBefore = bootstrap.Finances.Money;
            Click(View.EntranceBuyButton(2));
            yield return null;
            World.FlushDirtyChunks();

            Debug.Log($"[검증] 2단계 구매 클릭: 단계 {World.EntranceStage}, 소지금 {moneyBefore:N0} → {bootstrap.Finances.Money:N0}\n" +
                      $"        현재 줄 \"{View.EntranceInfoText}\" / 2단계 행 \"{View.EntranceRowText(2)}\" / 3단계 행 \"{View.EntranceRowText(3)}\"\n" +
                      $"        사유 줄 \"{View.EntranceStatusText}\"");
            Assert.AreEqual(2, World.EntranceStage, "클릭했는데 입구가 안 넓어졌다");
            Assert.AreEqual(moneyBefore - EntranceStages.Price(2), bootstrap.Finances.Money);
            StringAssert.Contains("2/3단계", View.EntranceInfoText, "열려 있는 상점이 새로 그려지지 않았다");
            StringAssert.Contains(Shop.EntranceOwned, View.EntranceRowText(2));
            Assert.IsFalse(View.EntranceBuyButton(2).interactable, "산 단계의 버튼이 아직 켜져 있다");
            StringAssert.Contains("입구를", View.EntranceStatusText, "방금 넓혔다는 안내가 없다");
            // 3단계는 5,000 인데 남은 돈은 8,000 → 살 수 있다
            Assert.IsTrue(View.EntranceBuyButton(3).interactable);

            Click(View.EntranceBuyButton(3));
            yield return null;
            World.FlushDirtyChunks();
            Assert.AreEqual(3, World.EntranceStage);
            Assert.AreEqual(moneyBefore - EntranceStages.Price(2) - EntranceStages.Price(3), bootstrap.Finances.Money);
            StringAssert.Contains("3/3단계", View.EntranceInfoText);
            StringAssert.Contains(Shop.EntranceOwned, View.EntranceRowText(3));
            Assert.IsFalse(View.EntranceBuyButton(2).interactable);
            Assert.IsFalse(View.EntranceBuyButton(3).interactable);
        }

        [UnityTest]
        public IEnumerator 설치물이_막으면_버튼이_꺼지고_사유_줄에_이름과_칸이_나오며_돈_부족보다_앞선다()
        {
            // 문 위 칸의 상자 (EntrancePassageTests 와 같은 무대) — 돈이 모자란 채로도 월드 사유가 먼저 보인다
            var above = new Vector3Int(16, -2, (int)SurfaceWorld.LaneZ);
            CellStage.Room(World, above, new Vector3Int(1, 2, 1));
            World.FlushDirtyChunks();
            bootstrap.Inventory.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(bootstrap.Yard.InstallBox(above), "무대: 문 위 상자");

            yield return OpenShop();
            Debug.Log($"[검증] 문 위 상자 + 소지금 0 → 사유 줄 \"{View.EntranceStatusText}\" / 2단계 행 \"{View.EntranceRowText(2)}\"");
            StringAssert.Contains("상자", View.EntranceStatusText);
            StringAssert.Contains($"{above.x}, {above.y}, {above.z}", View.EntranceStatusText);
            Assert.IsFalse(View.EntranceBuyButton(2).interactable);

            // 돈이 있어도 막힌다
            bootstrap.Finances.Earn(10000);
            View.Refresh();
            StringAssert.Contains("상자", View.EntranceStatusText);
            Assert.IsFalse(View.EntranceBuyButton(2).interactable, "설치물이 막는데 구매 버튼이 켜져 있다");
            StringAssert.DoesNotContain(Shop.EntranceNoMoney, View.EntranceRowText(2));

            // 철거하면 풀린다
            Assert.IsTrue(bootstrap.Yard.RemoveBox(bootstrap.Yard.Boxes[0]));
            View.Refresh();
            Assert.IsTrue(View.EntranceBuyButton(2).interactable, "철거했는데 구매 버튼이 안 켜졌다");
            StringAssert.Contains("폭 2.2m", View.EntranceStatusText);
        }

        [UnityTest]
        public IEnumerator 치트로_입구를_파면_열려_있는_상점이_새로_그려진다()
        {
            yield return OpenShop();
            StringAssert.Contains("1/3단계", View.EntranceInfoText);

            bootstrap.Cheats.cheatsEnabled = true;
            Assert.IsTrue(bootstrap.Cheats.HandleKey(UnityEngine.InputSystem.Key.F7));
            Assert.AreEqual(3, World.EntranceStage);
            Debug.Log($"[검증] F7 직후 열려 있는 상점: 현재 줄 \"{View.EntranceInfoText}\" / 사유 줄 \"{View.EntranceStatusText}\"");
            StringAssert.Contains("3/3단계", View.EntranceInfoText, "치트가 판 뒤 열려 있는 상점이 안 바뀌었다");
            StringAssert.Contains(Shop.EntranceOwned, View.EntranceRowText(2));
            StringAssert.Contains(Shop.EntranceOwned, View.EntranceRowText(3));
        }

        // ── 레이아웃 ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 입구_구매_버튼에_화면_레이캐스트가_닿는다()
        {
            bootstrap.Finances.Earn(10000);
            yield return OpenShop();
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");

            var sb = new StringBuilder($"[검증] 입구 구매 버튼 화면 레이캐스트 (화면 {Screen.width}x{Screen.height})\n");
            for (int stage = 2; stage <= 3; stage++)
            {
                var button = View.EntranceBuyButton(stage);
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
                var data = new PointerEventData(EventSystem.current) { position = screen };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(data, hits);
                bool onTop = hits.Count > 0 && (hits[0].gameObject == button.gameObject || hits[0].gameObject.transform.IsChildOf(button.transform));
                sb.AppendLine($"        {stage}단계 ({screen.x:0},{screen.y:0}) 결과 {hits.Count}건 맨 위 {(hits.Count > 0 ? hits[0].gameObject.name : "(없음)")}");
                Assert.IsTrue(onTop, $"{stage}단계 구매 버튼에 레이캐스트가 안 닿는다 — 화면 밖이거나 다른 UI 가 가리고 있다");
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 상점_두_열의_높이가_모두_패널_안이고_패널은_1080_안이다()
        {
            bootstrap.Finances.Earn(10000);
            yield return OpenShop();

            Debug.Log($"[검증] 상점 높이: 오른쪽 열 {View.ContentHeight:0} / 왼쪽 열 {View.LeftContentHeight:0} / 패널 {View.PanelHeightValue:0} / 기준 {UiFactory.ReferenceHeight:0}");
            Assert.LessOrEqual(View.ContentHeight, View.PanelHeightValue, "오른쪽 열(장비)이 패널을 넘는다");
            Assert.LessOrEqual(View.LeftContentHeight, View.PanelHeightValue, "왼쪽 열(판매 + 광산 입구 + 대출)이 패널을 넘는다");
            Assert.LessOrEqual(View.PanelHeightValue, UiFactory.ReferenceHeight, "패널이 화면 기준 높이(1080)를 넘는다");
            Assert.Greater(View.LeftContentHeight, 0f, "왼쪽 열 높이가 측정되지 않았다");
        }

        [UnityTest]
        public IEnumerator 입구_행_문구가_라벨_폭_안에_들고_사유_줄은_왼쪽_열_폭_안이다()
        {
            // 가장 긴 상태 문구가 나오게 한다: 돈 부족(2단계) + 앞 단계 필요(3단계)
            yield return OpenShop();

            var sb = new StringBuilder("[검증] 입구 행 문구와 폭\n");
            sb.AppendLine("        문구                                        글자폭    칸 폭   여유");
            for (int stage = 2; stage <= 3; stage++)
            {
                Text label = View.EntranceRowLabel(stage);
                float boxWidth = ((RectTransform)label.transform).rect.width;
                sb.AppendLine($"        {label.text,-40} {label.preferredWidth,7:0.0} {boxWidth,8:0} {boxWidth - label.preferredWidth,7:0.0}");
                Assert.LessOrEqual(label.preferredWidth, boxWidth, $"\"{label.text}\" 가 라벨 폭을 넘어 구매 버튼 밑으로 흘러 들어간다");
            }

            // 가장 긴 사유: 설치물 이름(가장 긴 쪽 "컨베이어") + 음수가 낀 좌표 (줄바꿈은 되지만 3줄 높이 안이어야 한다)
            Text status = View.EntranceStatusLabel;
            string longest = EntranceExpander.InstalledReason("컨베이어", new Vector3Int(-12, -5, 31));
            status.text = longest;
            Canvas.ForceUpdateCanvases();
            float statusWidth = ((RectTransform)status.transform).rect.width;
            float statusHeight = ((RectTransform)status.transform).rect.height;
            sb.AppendLine($"        사유 줄 최악 문구 \"{longest}\": 한 줄 폭 {status.preferredWidth:0} / 칸 폭 {statusWidth:0} / 높이 {status.preferredHeight:0} (3줄 칸 {statusHeight:0})");
            Debug.Log(sb.ToString());
            Assert.LessOrEqual(statusWidth, 560f - 24f, "사유 줄이 왼쪽 열 폭(560)을 넘어 오른쪽 열(x=600)을 침범한다");
            Assert.LessOrEqual(status.preferredHeight, statusHeight, "최악 사유 문구가 3줄 칸을 넘는다");
            View.Refresh();   // 시험이 덮어쓴 문구를 원래대로
        }

        [UnityTest]
        public IEnumerator 입구_확장은_상점_카탈로그_상품이_아니다()
        {
            yield return OpenShop();
            foreach (var good in ShopCatalog.All)
            {
                StringAssert.DoesNotContain("입구", good.DisplayName, "입구 확장이 카탈로그에 들어갔다");
                Assert.IsNotNull(View.BuyButtonOf(good), good.Id);
            }
            Assert.AreEqual(33, ShopCatalog.All.Length, "카탈로그 항목 수가 바뀌었다 (입구 확장 단계 행은 카탈로그가 아니다 — 3단계 ATV 1행으로 30 -> 31, 4단계 트럭 2행으로 31 -> 33)");
        }
    }
}
