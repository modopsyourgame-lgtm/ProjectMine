using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 상점 버튼을 "실제로 눌러" 보는 테스트.
    ///
    /// 기존 테스트는 Shop 로직을 직접 호출해서 통과했지만, 사용자 환경에서는 버튼이 안 눌렸다.
    /// 로직이 아니라 입력 경로 문제였기 때문이다. 그래서 두 층을 나눠 검사한다.
    ///
    ///  A. 입력 경로  — EventSystem 이 있는가, GraphicRaycaster 가 그 버튼을 맨 위로 돌려주는가.
    ///                  (ExecuteEvents 는 이 경로를 통째로 건너뛰므로 클릭 테스트로는 못 잡는다)
    ///  B. 버튼 배선  — ExecuteEvents 로 PointerClick 을 보내 소지금·인벤이 실제로 변하는가.
    /// </summary>
    public class ShopClickTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        ShopView shopView;
        Inventory inventory;
        Finances finances;
        PickaxeRack rack;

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

            shopView = bootstrap.ShopView;
            inventory = bootstrap.Inventory;
            finances = bootstrap.Finances;
            rack = bootstrap.Pickaxes;

            shopView.Open();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        /// <summary>버튼에 실제 PointerClick 을 보낸다.</summary>
        static void Click(Button button)
        {
            Assert.IsNotNull(button, "버튼이 없다");
            Assert.IsTrue(button.interactable, $"버튼 '{button.name}' 이 비활성이라 눌리지 않는다");
            ExecuteEvents.Execute(button.gameObject,
                                  new PointerEventData(EventSystem.current),
                                  ExecuteEvents.pointerClickHandler);
        }

        // --- A. 입력 경로 ---

        [UnityTest]
        public IEnumerator 씬에_EventSystem_이_있다()
        {
            yield return null;

            var systems = Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
            Debug.Log($"[검증] 씬의 EventSystem 개수 = {systems.Length}, EventSystem.current = " +
                      $"{(EventSystem.current != null ? EventSystem.current.name : "없음")}");

            // EventSystem 이 없으면 uGUI 버튼은 화면에 보여도 클릭이 전혀 먹지 않는다.
            Assert.Greater(systems.Length, 0, "씬에 EventSystem 이 없다. 버튼 클릭이 전혀 동작하지 않는다");
            Assert.IsNotNull(EventSystem.current, "EventSystem.current 가 비어 있다");
            Assert.IsNotNull(EventSystem.current.currentInputModule, "입력 모듈이 붙어 있지 않다");
        }

        [UnityTest]
        public IEnumerator 상점_캔버스에_GraphicRaycaster_가_있다()
        {
            yield return null;

            var raycaster = shopView.Canvas.GetComponent<GraphicRaycaster>();
            Debug.Log($"[검증] 상점 캔버스 renderMode={shopView.Canvas.renderMode}, " +
                      $"sortingOrder={shopView.Canvas.sortingOrder}, GraphicRaycaster={raycaster != null}");

            Assert.IsNotNull(raycaster, "상점 캔버스에 GraphicRaycaster 가 없다. 클릭이 전달되지 않는다");
        }

        [UnityTest]
        public IEnumerator 화면_레이캐스트가_상점_버튼에_닿는다()
        {
            // 다른 UI(상단 HUD, 하단 인벤)가 상점 패널 위를 덮어 클릭을 가로채지 않는지 본다.
            inventory.Add(ItemType.GoldDust, 30);
            shopView.Refresh();
            yield return null;

            var button = shopView.SellButton(ItemType.GoldDust);
            var rect = (RectTransform)button.transform;
            Vector3 screenPoint = RectTransformUtility.WorldToScreenPoint(null, rect.position);

            var pointer = new PointerEventData(EventSystem.current) { position = screenPoint };
            var results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, results);

            var sb = new StringBuilder($"[검증] 사금 판매 버튼 화면 좌표 {screenPoint} 레이캐스트 결과 " +
                                       $"{results.Count}건 (화면 {Screen.width}x{Screen.height})" +
                                       System.Environment.NewLine);
            foreach (var r in results)
                sb.AppendLine($"        {r.gameObject.name}  (캔버스 정렬 {r.sortingOrder}, 깊이 {r.depth})");
            Debug.Log(sb.ToString());

            Assert.Greater(results.Count, 0, "버튼 위치에서 레이캐스트가 아무것도 못 맞혔다");

            var top = results[0].gameObject;
            bool hitsButton = top == button.gameObject || top.transform.IsChildOf(button.transform);
            Assert.IsTrue(hitsButton,
                $"버튼 대신 '{top.name}' 이 클릭을 가로챈다");
        }

        // --- B. 버튼 배선 ---

        [UnityTest]
        public IEnumerator 아이템_전량_판매_버튼이_실제로_동작한다()
        {
            var sb = new StringBuilder("[검증] 종류별 전량 판매 버튼 클릭" + System.Environment.NewLine);
            var counts = new (ItemType type, int amount)[]
            {
                (ItemType.CopperOre, 23),
                (ItemType.IronOre, 11),
                (ItemType.GoldOre, 4),
                (ItemType.GoldDust, 37),
            };

            foreach (var (type, amount) in counts) inventory.Add(type, amount);
            shopView.Refresh();
            yield return null;

            foreach (var (type, amount) in counts)
            {
                int before = finances.Money;
                int expected = amount * PriceTable.SellPrice(type);

                Click(shopView.SellButton(type));
                yield return null;

                sb.AppendLine($"        {ItemDatabase.DisplayName(type),-4} {amount,3}개 x {PriceTable.SellPrice(type),2} " +
                              $"= {expected,5} → 소지금 {before:N0} → {finances.Money:N0}, " +
                              $"인벤 잔량 {inventory.TotalCount(type)}");

                Assert.AreEqual(before + expected, finances.Money, $"{type} 판매 금액이 다르다");
                Assert.AreEqual(0, inventory.TotalCount(type), $"{type} 가 인벤에 남아 있다");
            }

            Debug.Log(sb.ToString());
            Assert.AreEqual(0, inventory.TotalCount(), "전부 팔았는데 인벤이 비지 않았다");
        }

        [UnityTest]
        public IEnumerator 개당_판매_버튼이_실제로_동작한다()
        {
            inventory.Add(ItemType.GoldDust, 5);
            shopView.Refresh();
            yield return null;

            var sb = new StringBuilder("[검증] 개당 판매(-1) 버튼 클릭" + System.Environment.NewLine);
            int unit = PriceTable.SellPrice(ItemType.GoldDust);

            for (int i = 0; i < 3; i++)
            {
                int beforeMoney = finances.Money;
                int beforeCount = inventory.TotalCount(ItemType.GoldDust);

                Click(shopView.SellOneButton(ItemType.GoldDust));
                yield return null;

                sb.AppendLine($"        {i + 1}번째 클릭: 사금 {beforeCount} → {inventory.TotalCount(ItemType.GoldDust)}, " +
                              $"소지금 {beforeMoney} → {finances.Money}");

                Assert.AreEqual(beforeCount - 1, inventory.TotalCount(ItemType.GoldDust), "한 번에 1개만 빠져야 한다");
                Assert.AreEqual(beforeMoney + unit, finances.Money, "개당 금액이 다르다");
            }

            Debug.Log(sb.ToString());
            Assert.AreEqual(2, inventory.TotalCount(ItemType.GoldDust));
            Assert.AreEqual(3 * unit, finances.Money);
        }

        [UnityTest]
        public IEnumerator 아이템이_없으면_판매_버튼이_비활성이다()
        {
            shopView.Refresh();
            yield return null;

            Debug.Log($"[검증] 빈 인벤에서 판매 버튼 상태: 전량={shopView.SellButton(ItemType.CopperOre).interactable}, " +
                      $"개당={shopView.SellOneButton(ItemType.CopperOre).interactable}");

            Assert.IsFalse(shopView.SellButton(ItemType.CopperOre).interactable);
            Assert.IsFalse(shopView.SellOneButton(ItemType.CopperOre).interactable);

            inventory.Add(ItemType.CopperOre, 1);
            shopView.Refresh();
            yield return null;

            Assert.IsTrue(shopView.SellButton(ItemType.CopperOre).interactable, "아이템이 있는데 판매 버튼이 비활성이다");
            Assert.IsTrue(shopView.SellOneButton(ItemType.CopperOre).interactable);
        }

        [UnityTest]
        public IEnumerator 곡괭이_구매_버튼_3종이_실제로_동작한다()
        {
            finances.Earn(10000);
            shopView.Refresh();
            yield return null;

            var sb = new StringBuilder("[검증] 곡괭이 구매 버튼 클릭" + System.Environment.NewLine);
            foreach (var tier in new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel })
            {
                int before = finances.Money;
                int price = PriceTable.PickaxePrice(tier);

                Click(shopView.BuyButton(tier));
                yield return null;

                sb.AppendLine($"        {PriceTable.DisplayName(tier),-8} {price,5:N0} → 소지금 {before:N0} → {finances.Money:N0}, " +
                              $"보유={rack.Owns(tier)}, 장착={rack.Equipped}");

                Assert.AreEqual(before - price, finances.Money, $"{tier} 구매 금액이 다르다");
                Assert.IsTrue(rack.Owns(tier), $"{tier} 를 샀는데 보유 목록에 없다");
                Assert.AreEqual(tier, rack.Equipped, "산 곡괭이가 즉시 장착되지 않았다");
                Assert.AreEqual(tier, bootstrap.Miner.pickaxe, "미너에 반영되지 않았다");
            }

            Debug.Log(sb.ToString());
            Assert.AreEqual(10000 - 100 - 800 - 4000, finances.Money);
        }

        [UnityTest]
        public IEnumerator 곡괭이_판매_버튼이_실제로_동작한다()
        {
            finances.Earn(5000);
            shopView.Refresh();
            yield return null;

            Click(shopView.BuyButton(PickaxeTier.Iron));
            yield return null;

            int before = finances.Money;
            int resale = PriceTable.PickaxeResale(PickaxeTier.Iron);

            Click(shopView.TierSellButton(PickaxeTier.Iron));
            yield return null;

            Debug.Log($"[검증] 철 곡괭이 구매 후 판매: 재판매가 {resale} (구매가 800 의 70%)\n" +
                      $"        소지금 {before:N0} → {finances.Money:N0}, 보유={rack.Owns(PickaxeTier.Iron)}, " +
                      $"장착={rack}, 미너 보유={bootstrap.Miner.HasPickaxe}");

            Assert.AreEqual(before + resale, finances.Money);
            Assert.IsFalse(rack.Owns(PickaxeTier.Iron));
            Assert.IsFalse(bootstrap.Miner.HasPickaxe, "마지막 곡괭이를 팔았으면 맨손이어야 한다");
        }

        [UnityTest]
        public IEnumerator 상환_버튼_3종이_실제로_동작한다()
        {
            finances.Earn(12000);
            shopView.Refresh();
            yield return null;

            var sb = new StringBuilder("[검증] 대출 상환 버튼 클릭" + System.Environment.NewLine);
            sb.AppendLine($"        시작: {finances}");

            // 100 상환
            Click(shopView.RepayButton(0));
            yield return null;
            sb.AppendLine($"        100 상환 후:   {finances}");
            Assert.AreEqual(9900, finances.Debt);
            Assert.AreEqual(11900, finances.Money);

            // 1,000 상환
            Click(shopView.RepayButton(1));
            yield return null;
            sb.AppendLine($"        1,000 상환 후: {finances}");
            Assert.AreEqual(8900, finances.Debt);
            Assert.AreEqual(10900, finances.Money);

            // 전액 상환
            Click(shopView.RepayButton(2));
            yield return null;
            sb.AppendLine($"        전액 상환 후:  {finances}");
            Assert.AreEqual(0, finances.Debt);
            Assert.AreEqual(10900 - 8900, finances.Money, "부채보다 많이 빠져나갔다");
            Assert.IsTrue(finances.IsDebtCleared);

            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 사금을_팔아_곡괭이를_사는_전_과정이_버튼만으로_된다()
        {
            // SPEC 1장 루프의 첫 칸을 전부 클릭으로만 해본다.
            inventory.Add(ItemType.GoldDust, 20);
            shopView.Refresh();
            yield return null;

            Click(shopView.SellButton(ItemType.GoldDust));
            yield return null;
            int afterSell = finances.Money;

            Click(shopView.BuyButton(PickaxeTier.Wood));
            yield return null;

            Debug.Log($"[검증] 클릭만으로 사금 20개 판매 → {afterSell} → 나무 곡괭이 구매\n" +
                      $"        {finances}, {rack}, 미너 곡괭이 보유={bootstrap.Miner.HasPickaxe}");

            Assert.AreEqual(100, afterSell, "사금 20개 = 100 이어야 한다");
            Assert.AreEqual(0, finances.Money);
            Assert.IsTrue(bootstrap.Miner.HasPickaxe);
            Assert.AreEqual(PickaxeTier.Wood, bootstrap.Miner.pickaxe);
        }
    }
}
