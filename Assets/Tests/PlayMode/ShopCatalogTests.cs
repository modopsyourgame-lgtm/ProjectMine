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

namespace ProjectMine.Tests
{
    /// <summary>
    /// **상점에서 파는 물건이 전부 실제로 화면에 그려지는가.**
    ///
    /// 2a 에서 추출기 3종과 상자를 만들어 놓고 상점에 넣는 것을 빠뜨렸는데,
    /// 213개 테스트가 전부 통과했다. 구매 경로를 코드로 직접 부르는 테스트만 있었고
    /// "상점 UI 에 그 항목이 있는가" 를 보는 테스트가 없었기 때문이다.
    ///
    /// 그래서 이 파일은 하드코딩된 목록을 쓰지 않는다. <see cref="ShopCatalog.All"/> 을 돌며
    /// 모든 항목을 검사한다. 카탈로그에 상품을 추가하면 이 테스트가 자동으로 그것도 요구한다.
    /// </summary>
    public class ShopCatalogTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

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

        [UnityTest]
        public IEnumerator 카탈로그의_모든_상품이_상점에_버튼으로_그려진다()
        {
            var view = bootstrap.ShopView;
            view.Open();
            yield return null;

            var sb = new StringBuilder("[검증] 상점 카탈로그 전 항목 렌더링" + System.Environment.NewLine);
            sb.AppendLine("        상품              가격    재판매   구매버튼  판매버튼");
            sb.AppendLine("        ------------------------------------------------------");

            foreach (var good in ShopCatalog.All)
            {
                var buy = view.BuyButtonOf(good);
                var sell = view.SellButtonOf(good);
                string row = view.RowTextOf(good);

                sb.AppendLine($"        {good.DisplayName,-14} {good.Price,7:N0} {good.Resale,8:N0}   " +
                              $"{(buy != null ? "있음" : "없음"),-8}  {(sell != null ? "있음" : "없음")}");

                Assert.IsTrue(buy != null, $"{good.DisplayName} 의 구매 버튼이 상점에 없다 (Id={good.Id})");
                Assert.IsTrue(sell != null, $"{good.DisplayName} 의 판매 버튼이 상점에 없다 (Id={good.Id})");
                Assert.IsFalse(string.IsNullOrEmpty(row), $"{good.DisplayName} 의 행 텍스트가 비어 있다");
                StringAssert.Contains(good.DisplayName, row, $"{good.Id} 행에 이름이 없다");
            }

            Debug.Log(sb.ToString());
            Assert.AreEqual(33, ShopCatalog.All.Length,
                            "카탈로그 항목 수가 바뀌었다. 곡괭이 3 + 드릴 1(2e-1) + 평탄화 도구 1(B-2) + 수레 1 + 추출기 3 + 용광로·주조기·조합기 3(2d-2) + " +
                            "저장고 3(상자·금고·컨테이너, 2e-2) + 컨베이어 8(정밀좌·정밀우 포함) + 레일 2 + 레버 1 + 하역장·적재장 2 + 판매기 1 + " +
                            "언로더 1(2e-2 후속) + 차량 3(ATV 3단계 + 소형·대형 트럭 4단계) = 33");
        }

        [UnityTest]
        public IEnumerator 카탈로그의_모든_구매버튼에_레이캐스트가_닿는다()
        {
            // ExecuteEvents 는 EventSystem 과 레이캐스터를 건너뛴다. 그것만으로는
            // "그려지는데 클릭만 죽은" 상태를 못 잡는다 (이 프로젝트가 한 번 겪었다).
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");

            var view = bootstrap.ShopView;
            view.Open();
            yield return null;
            yield return null;

            var sb = new StringBuilder($"[검증] 카탈로그 구매 버튼 화면 레이캐스트 " +
                                       $"(화면 {Screen.width}x{Screen.height})" + System.Environment.NewLine);
            int hitCount = 0;

            foreach (var good in ShopCatalog.All)
            {
                var button = view.BuyButtonOf(good);
                Assert.IsTrue(button != null, $"{good.Id} 구매 버튼이 없다");

                Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
                var data = new PointerEventData(EventSystem.current) { position = screen };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(data, hits);

                bool onTop = hits.Count > 0
                             && (hits[0].gameObject == button.gameObject
                                 || hits[0].gameObject.transform.IsChildOf(button.transform));
                if (onTop) hitCount++;

                sb.AppendLine($"        {good.DisplayName,-14} 좌표 ({screen.x,6:0},{screen.y,6:0})  " +
                              $"결과 {hits.Count}건  " +
                              (hits.Count > 0 ? $"맨 위 {hits[0].gameObject.name}" : "(없음)"));

                Assert.IsTrue(onTop,
                    $"{good.DisplayName} 구매 버튼에 레이캐스트가 안 닿는다 — " +
                    $"화면 밖이거나 다른 UI 가 가리고 있다. 좌표 {screen}, 결과 {hits.Count}건");
            }

            sb.AppendLine($"        {hitCount}/{ShopCatalog.All.Length} 개 버튼이 맨 위로 잡힌다");
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 상점_패널이_화면_안에_들어간다()
        {
            var view = bootstrap.ShopView;
            view.Open();
            yield return null;
            yield return null;

            // 카탈로그가 늘면 패널이 화면 밖으로 자라는지 여기서 잡는다.
            var panel = view.Canvas.transform.Find("ShopPanel") as RectTransform;
            Assert.IsTrue(panel != null, "ShopPanel 을 찾지 못했다");

            var corners = new Vector3[4];
            panel.GetWorldCorners(corners);
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (var c in corners)
            {
                minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x);
                minY = Mathf.Min(minY, c.y); maxY = Mathf.Max(maxY, c.y);
            }

            Debug.Log($"[검증] 상점 패널이 화면 안에 들어가는가\n" +
                      $"        패널 {panel.sizeDelta.x:0} x {panel.sizeDelta.y:0}\n" +
                      $"        화면 {Screen.width} x {Screen.height}\n" +
                      $"        차지 범위 x {minX:0}~{maxX:0}, y {minY:0}~{maxY:0}\n" +
                      $"        카탈로그 {ShopCatalog.All.Length}개 항목 + 판매 6행(2e-1: 다이아몬드·에메랄드 추가) + 상환 3버튼");

            Assert.GreaterOrEqual(minX, -1f, "패널이 화면 왼쪽으로 넘친다");
            Assert.LessOrEqual(maxX, Screen.width + 1f, "패널이 화면 오른쪽으로 넘친다");
            Assert.GreaterOrEqual(minY, -1f, "패널이 화면 아래로 넘친다 — 스크롤이 필요하다");
            Assert.LessOrEqual(maxY, Screen.height + 1f, "패널이 화면 위로 넘친다 — 스크롤이 필요하다");
        }

        [UnityTest]
        public IEnumerator 실제_클릭으로_사면_소지금이_줄고_보유_개수가_는다()
        {
            var view = bootstrap.ShopView;
            var shop = bootstrap.Shop;

            // 카탈로그 전부를 살 수 있을 만큼 준다
            int total = 0;
            foreach (var g in ShopCatalog.All) total += g.Price;
            bootstrap.Finances.Earn(total);

            view.Open();
            yield return null;

            var sb = new StringBuilder("[검증] 카탈로그 전 항목 실제 클릭 구매" + System.Environment.NewLine);
            sb.AppendLine("        상품              가격   소지금 전→후        보유 전→후");
            sb.AppendLine("        ---------------------------------------------------------");

            foreach (var good in ShopCatalog.All)
            {
                int moneyBefore = bootstrap.Finances.Money;
                int ownedBefore = shop.OwnedCount(good);

                Click(view.BuyButtonOf(good));
                yield return null;

                int moneyAfter = bootstrap.Finances.Money;
                int ownedAfter = shop.OwnedCount(good);

                sb.AppendLine($"        {good.DisplayName,-14} {good.Price,6:N0}  " +
                              $"{moneyBefore,7:N0} → {moneyAfter,-7:N0}  {ownedBefore} → {ownedAfter}");

                Assert.AreEqual(moneyBefore - good.Price, moneyAfter,
                                $"{good.DisplayName} 구매 후 소지금이 정확히 {good.Price} 만큼 줄지 않았다");
                Assert.AreEqual(ownedBefore + 1, ownedAfter,
                                $"{good.DisplayName} 구매 후 보유 개수가 안 늘었다");

                // 카탈로그 19종 > 인벤 18칸 (광산수레가 아이템이 된 뒤). 확인한 설치물은 인벤에서 치워 자리를 비운다 —
                // 돈은 건드리지 않으므로 마지막 0 검사는 그대로다. 곡괭이는 랙이 들고 있으니 둔다.
                if (good.Kind != ShopGoodKind.Pickaxe) bootstrap.Inventory.Remove(Shop.ItemOf(good), 1);
            }

            Debug.Log(sb.ToString());
            Assert.AreEqual(0, bootstrap.Finances.Money, "전 항목을 사고 나면 딱 0 이어야 한다");
        }

        [UnityTest]
        public IEnumerator 여러_개_살_수_있는_물건은_개수로_쌓인다()
        {
            var view = bootstrap.ShopView;
            var shop = bootstrap.Shop;
            bootstrap.Finances.Earn(100000);
            view.Open();
            yield return null;

            var sb = new StringBuilder("[검증] 중복 구매 가능 여부 (Stackable)" + System.Environment.NewLine);

            // 설치물·곡괭이는 인벤 칸에 들어간다 — 종류마다 한 칸씩 (광석과 같은 인벤이다). 카탈로그 19종 > 인벤 18칸이라
            // 한꺼번에 다 들고 있을 수 없으므로 살 때마다 "한 칸 늘었다" 를 보고 곡괭이 아닌 것은 치운다.
            foreach (var good in ShopCatalog.All)
            {
                int before = shop.OwnedCount(good);
                int slotsBefore = bootstrap.Inventory.UsedSlots();
                Click(view.BuyButtonOf(good));
                yield return null;
                Click(view.BuyButtonOf(good));
                yield return null;
                int after = shop.OwnedCount(good);
                int slotsAfter = bootstrap.Inventory.UsedSlots();

                int expected = good.Stackable ? before + 2 : 1;
                sb.AppendLine($"        {good.DisplayName,-14} 두 번 클릭 → {before} → {after} " +
                              $"({(good.Stackable ? "개수로 쌓임" : "하나만")}), 인벤 칸 {slotsBefore} → {slotsAfter}");

                Assert.AreEqual(expected, after,
                    good.Stackable
                        ? $"{good.DisplayName} 은 여러 개 살 수 있어야 한다"
                        : $"{good.DisplayName} 이 두 개가 됐다");
                Assert.AreEqual(slotsBefore + 1, slotsAfter, $"{good.DisplayName} 이 인벤 한 칸을 쓰지 않았다");
                if (good.Kind != ShopGoodKind.Pickaxe) bootstrap.Inventory.Remove(Shop.ItemOf(good), after - before);
            }

            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 재판매가_구매가의_70퍼센트다()
        {
            var view = bootstrap.ShopView;
            bootstrap.Finances.Earn(100000);
            view.Open();
            yield return null;

            var sb = new StringBuilder("[검증] 카탈로그 전 항목 재판매 (SPEC 7장: 구매가의 70%)"
                                       + System.Environment.NewLine);
            sb.AppendLine("        상품              구매가   기대 70%   실제 환급");
            sb.AppendLine("        -----------------------------------------------");

            foreach (var good in ShopCatalog.All)
            {
                Click(view.BuyButtonOf(good));
                yield return null;

                int expected = Mathf.FloorToInt(good.Price * PriceTable.EquipmentResaleRate);
                int before = bootstrap.Finances.Money;
                Click(view.SellButtonOf(good));
                yield return null;
                int refund = bootstrap.Finances.Money - before;

                sb.AppendLine($"        {good.DisplayName,-14} {good.Price,7:N0} {expected,9:N0} {refund,10:N0}");
                Assert.AreEqual(expected, refund, $"{good.DisplayName} 재판매가 70% 가 아니다");
                Assert.AreEqual(expected, good.Resale, $"{good.DisplayName} 의 Resale 계산이 다르다");
            }

            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator F8_치트가_설치물을_지급하고_치트를_끄면_죽는다()
        {
            var cheats = bootstrap.Cheats;
            var inv = bootstrap.Inventory;

            Assert.AreEqual(0, inv.TotalCount(ItemType.StorageBox), "시작 인벤은 비어 있어야 한다");
            bool handled = cheats.HandleKey(UnityEngine.InputSystem.Key.F8);
            yield return null;

            int n = cheats.machinesPerPress;
            Debug.Log($"[검증] F8 설치물 치트 (1회 {n}개씩, 인벤으로)\n" +
                      $"        휴대용 {inv.TotalCount(ItemType.ExtractorPortable)} / " +
                      $"고정형 {inv.TotalCount(ItemType.ExtractorFixed)} / " +
                      $"대형 {inv.TotalCount(ItemType.ExtractorLarge)} / 상자 {inv.TotalCount(ItemType.StorageBox)}\n" +
                      $"        HandleKey 반환={handled}\n        {inv}");

            Assert.IsTrue(handled, "HandleKey(F8) 가 처리되지 않았다");
            Assert.AreEqual(n, inv.TotalCount(ItemType.ExtractorPortable));
            Assert.AreEqual(n, inv.TotalCount(ItemType.ExtractorFixed));
            Assert.AreEqual(n, inv.TotalCount(ItemType.ExtractorLarge));
            Assert.AreEqual(n, inv.TotalCount(ItemType.StorageBox));

            // 치트를 끄면 아무것도 하지 않는다
            cheats.cheatsEnabled = false;
            bool off = cheats.HandleKey(UnityEngine.InputSystem.Key.F8);
            yield return null;

            Debug.Log($"[검증] 치트 꺼짐 / F8 → 반환={off}, 상자 {inv.TotalCount(ItemType.StorageBox)}개 (그대로)");
            Assert.IsFalse(off, "치트를 껐는데 F8 이 처리됐다");
            Assert.AreEqual(n, inv.TotalCount(ItemType.StorageBox), "치트를 껐는데 재고가 늘었다");
        }

        [UnityTest]
        public IEnumerator 평탄화_도구는_곡괭이_구획의_단품이고_500에_사서_350에_팔며_상점_패널은_화면_안이다()
        {
            var good = new ShopGood(ShopGoodKind.Flattener);
            var view = bootstrap.ShopView;
            var shop = bootstrap.Shop;
            var inv = bootstrap.Inventory;

            Assert.AreEqual(500, good.Price);
            Assert.AreEqual(PriceTable.FlattenerPrice, good.Price);
            Assert.AreEqual(350, good.Resale, "판매는 다른 장비와 같은 구매가의 70%");
            Assert.AreEqual("곡괭이", good.SectionTitle, "곡괭이 구획에 얹는다 — 새 구획을 열면 상점 패널이 1080 을 넘는다");
            Assert.IsFalse(good.Stackable, "곡괭이처럼 단품이다 (보유 중이면 못 산다)");
            Assert.AreEqual(ItemType.Flattener, Shop.ItemOf(good));
            Assert.AreEqual("평탄화 도구", good.DisplayName);

            var pickaxeSection = new List<string>();
            foreach (var g in ShopCatalog.Of(ShopGoodKind.Pickaxe)) pickaxeSection.Add(g.DisplayName);
            CollectionAssert.AreEqual(new[] { "나무 곡괭이", "철 곡괭이", "강철 곡괭이", "드릴", "평탄화 도구" }, pickaxeSection);

            bootstrap.Finances.Earn(5000);
            view.Open();
            yield return null;

            Click(view.BuyButtonOf(good));
            yield return null;
            Assert.AreEqual(1, shop.OwnedCount(good));
            Assert.AreEqual(4500, bootstrap.Finances.Money);
            Assert.AreEqual("보유 중", shop.BuyBlockReason(good));
            StringAssert.Contains("보유", view.RowTextOf(good));
            Click(view.BuyButtonOf(good));
            yield return null;
            Assert.AreEqual(1, shop.OwnedCount(good), "단품인데 두 개가 됐다");

            // 산 도구는 핫바 첫 빈 칸에 약자 `평탄` · 개수 대신 "보유" 로 그려진다
            Assert.AreEqual(ItemType.Flattener, inv.GetSlot(0).Type);
            Assert.AreEqual("평탄", bootstrap.HotbarView.NameText(0));
            Assert.AreEqual("보유", bootstrap.HotbarView.CountText(0));

            Click(view.SellButtonOf(good));
            yield return null;
            Assert.AreEqual(0, shop.OwnedCount(good));
            Assert.AreEqual(4500 + 350, bootstrap.Finances.Money);

            Debug.Log($"[검증] 평탄화 도구 상점: {good} 곡괭이 구획 단품, 사면 핫바 `평탄`/보유, 팔면 350. 상점 패널 내용 {view.ContentHeight:0}px / 패널 {view.PanelHeightValue:0}px / 기준 {UiFactory.ReferenceHeight:0}px");
            Assert.LessOrEqual(view.PanelHeightValue, UiFactory.ReferenceHeight, "상점 패널이 기준 해상도 세로를 넘는다");
            Assert.LessOrEqual(view.ContentHeight, view.PanelHeightValue, "오른쪽 열이 패널 밖으로 넘친다");
        }

        static void Click(UnityEngine.UI.Button button)
        {
            ExecuteEvents.Execute(button.gameObject,
                                  new PointerEventData(EventSystem.current),
                                  ExecuteEvents.pointerClickHandler);
        }
    }
}
